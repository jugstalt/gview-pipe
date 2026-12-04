using Acornima.Ast;
using gView.Pipe.Abstraction.Expressions;
using gView.Pipe.Core.Options;
using Jint;
using JsEngine = Jint.Engine;
using Jint.Native;
using Jint.Native.Function;
using Jint.Native.Json;
using Jint.Runtime;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;

namespace gView.Pipe.Core.Expressions;

/// <summary>
/// JavaScript (Jint) for <c>{{ }}</c> expressions and Code nodes: sandboxed, no CLR access, time/memory/recursion limits.
/// Data crosses the boundary as JSON only.
/// <para>
/// Plain references like <c>{{ $json.a.b }}</c> are read without JavaScript (<see cref="PipeFastPath"/>). Scopes that share
/// their <see cref="PipeExpressionScope.Input"/> list, as all scopes of one node run do, share engines: an engine is set up
/// once and gets only the item, its index and the time for each evaluation (ADR 0046). Other scopes get a fresh engine.
/// </para>
/// </summary>
public sealed class PipeJavaScriptEngine : IPipeExpressionEvaluator, IPipeScriptRunner
{
    private const string Open = "{{";
    private const string Close = "}}";
    private const int MaxCachedScripts = 2000;

    // $json, $input and $node are lazy views on the data of the host functions: a node evaluates expressions once per
    // item, and converting what an expression doesn't read was most of the work (ADR 0046)
    private const string PreludeSource = """
        Object.defineProperty(globalThis, '$json', {
            get: function () { return __json(); },
            set: function (value) { __setJson(value); }
        });
        var $node = new Proxy({}, {
            get: function (target, name) {
                if (typeof name !== 'string') return undefined;
                var items = __nodeItems(name);
                return items === undefined ? undefined : { json: items.length > 0 ? items[0] : null, all: items };
            }
        });
        // reading an undefined variable fails (in __var) instead of passing "undefined" on to a script or database
        var $vars = new Proxy({}, {
            get: function (target, name) {
                if (typeof name !== 'string' || name === 'toJSON' || name === 'then') return undefined;
                return __var(name);
            },
            has: function (target, name) { return typeof name === 'string' && __hasVar(name); },
            ownKeys: function () { return __varNames(); },
            getOwnPropertyDescriptor: function (target, name) {
                return typeof name === 'string' && __hasVar(name) ? { value: __var(name), enumerable: true, configurable: true } : undefined;
            }
        });
        // the record set of the current record (ADR 0049); null outside set mode
        Object.defineProperty(globalThis, '$set', {
            get: function () { return __set(); }
        });
        var $input = {
            all: function () { return __input(); },
            first: function () { var items = $input.all(); return items.length > 0 ? items[0] : undefined; }
        };
        var console = {
            log: function () {
                __log(Array.prototype.map.call(arguments, function (a) { return typeof a === 'string' ? a : JSON.stringify(a); }).join(' '));
            }
        };
        """;

    static private readonly Prepared<Script> Prelude = JsEngine.PrepareScript(PreludeSource, strict: true);

    private readonly PipeScriptOptions _options;
    private readonly ConcurrentDictionary<string, Prepared<Script>> _scripts = new();
    private readonly ConcurrentDictionary<string, Template> _templates = new();
    private readonly ConditionalWeakTable<object, SessionPool> _pools = new();

    public PipeJavaScriptEngine(IOptions<PipeCoreOptions> options)
    {
        _options = options.Value.Scripts;
    }

    /// <summary>Off only in tests that compare the fast path with JavaScript.</summary>
    internal bool FastPaths { get; set; } = true;

    public bool ContainsExpression(string text) => text.Contains(Open, StringComparison.Ordinal);

    public JsonNode? Evaluate(string template, PipeExpressionScope scope)
    {
        var parsed = GetTemplate(template);
        if (!parsed.HasExpression)
        {
            return JsonValue.Create(template);
        }

        var pool = PoolFor(scope);
        Session? session = null;
        try
        {
            if (parsed.Segments.Count == 1)
            {
                return EvaluateSegment(parsed.Segments[0], scope, pool, ref session);
            }

            var builder = new StringBuilder();
            foreach (var segment in parsed.Segments)
            {
                builder.Append(segment.IsExpression ? ToText(EvaluateSegment(segment, scope, pool, ref session)) : segment.Text);
            }
            return JsonValue.Create(builder.ToString());
        }
        catch
        {
            // an engine that stopped in the middle (timeout, memory) is not used again
            session?.Dispose();
            session = null;
            throw;
        }
        finally
        {
            if (session is not null)
            {
                pool?.Return(session);
            }
        }
    }

    public JsonNode? Run(
        string code,
        PipeExpressionScope scope,
        IReadOnlyDictionary<string, JsonNode?>? variables = null,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        var pool = PoolFor(scope);
        var session = pool?.Rent(SessionKind.Code, cancellationToken) ?? CreateSession(SessionKind.Code, cancellationToken);
        var names = new List<string>();
        try
        {
            session.Bind(scope, log);
            foreach (var (name, value) in variables ?? new Dictionary<string, JsonNode?>())
            {
                session.Engine.SetValue(name, ToJs(session.Engine, value));
                names.Add(name);
            }

            // the code is a function body, so "return" works; the wrapper adds one line before the user code
            var script = Prepare($"(function () {{\n{code}\n}})()", "code");
            var result = Execute(session.Engine, script, "code", lineOffset: -1, cancellationToken);

            // the variables (e.g. all items) must not stay alive in a pooled engine
            foreach (var name in names)
            {
                session.Engine.SetValue(name, JsValue.Undefined);
            }
            session.Release();
            pool?.Return(session);
            return result;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    /// <summary>How many expressions of the scopes sharing <paramref name="input"/> went to JavaScript, and the first one.</summary>
    internal (int Count, string? First) JavaScriptEvaluations(object input)
        => _pools.TryGetValue(input, out var pool) ? (pool.JavaScriptEvaluations, pool.FirstJavaScriptExpression) : (0, null);

    private JsonNode? EvaluateSegment(Segment segment, PipeExpressionScope scope, SessionPool? pool, ref Session? session)
    {
        if (FastPaths && segment.Path is { } path && path.TryRead(scope, out var value))
        {
            return value;
        }

        pool?.CountJavaScript(segment.Text);
        if (session is null)
        {
            session = pool?.Rent(SessionKind.Expression, CancellationToken.None) ?? CreateSession(SessionKind.Expression, CancellationToken.None);
            session.Bind(scope, log: null);
        }

        // parentheses make object literals ({ a: 1 }) expressions instead of blocks
        var script = segment.Script ??= Prepare($"({segment.Text}\n)", segment.Text);
        var result = Execute(session.Engine, script, segment.Text, lineOffset: 0, CancellationToken.None);
        session.Release();
        return result;
    }

    private SessionPool? PoolFor(PipeExpressionScope scope)
        => scope.Input is { } input ? _pools.GetValue(input, _ => new SessionPool(this)) : null;

    private Session CreateSession(SessionKind kind, CancellationToken cancellationToken)
    {
        var code = kind == SessionKind.Code;
        var engine = new JsEngine(options =>
        {
            options.Strict();
            options.LimitRecursion(_options.MaxRecursionDepth);
            var memory = code ? _options.CodeMemoryLimitBytes : _options.MemoryLimitBytes;
            if (memory > 0)
            {
                options.LimitMemory(memory);
            }
            options.TimeoutInterval(code ? _options.CodeTimeout : _options.ExpressionTimeout);
            if (!code && _options.ExpressionMaxStatements > 0)
            {
                options.MaxStatements(_options.ExpressionMaxStatements);
            }
            if (cancellationToken.CanBeCanceled)
            {
                options.CancellationToken(cancellationToken);
            }
        });
        return new Session(engine, kind, cancellationToken);
    }

    private Template GetTemplate(string template)
    {
        if (_templates.TryGetValue(template, out var cached))
        {
            return cached;
        }

        var parsed = new Template(Parse(template).Select(s => new Segment(s.IsExpression, s.Text, s.IsExpression ? PipeFastPath.TryParse(s.Text) : null)).ToList());
        if (_templates.Count >= MaxCachedScripts)
        {
            _templates.Clear();
        }
        _templates[template] = parsed;
        return parsed;
    }

    private Prepared<Script> Prepare(string source, string label)
    {
        if (_scripts.TryGetValue(source, out var cached))
        {
            return cached;
        }

        try
        {
            var prepared = JsEngine.PrepareScript(source, strict: true);
            if (_scripts.Count >= MaxCachedScripts)
            {
                _scripts.Clear();
            }
            _scripts[source] = prepared;
            return prepared;
        }
        catch (Exception ex)
        {
            throw new PipeExpressionException($"Syntax error in '{Shorten(label)}': {ex.Message}", ex);
        }
    }

    static private JsonNode? Execute(JsEngine engine, Prepared<Script> script, string label, int lineOffset, CancellationToken cancellationToken)
    {
        try
        {
            return FromJs(engine, engine.Evaluate(script));
        }
        catch (PipeExpressionException)
        {
            throw;
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (JavaScriptException ex)
        {
            var line = ex.Location.Start.Line + lineOffset;
            var where = lineOffset != 0 && line > 0 ? $" (line {line})" : "";
            throw new PipeExpressionException($"{ex.Message}{where} in '{Shorten(label)}'", ex);
        }
        catch (Exception ex)
        {
            // timeout, memory, recursion and statement limits
            throw new PipeExpressionException($"{ex.Message} in '{Shorten(label)}'", ex);
        }
    }

    static private JsValue ToJs(JsEngine engine, JsonNode? value)
        => value is null ? JsValue.Null : new JsonParser(engine).Parse(value.ToJsonString());

    /// <summary>Back to JSON through JSON.stringify: undefined → null, Date → ISO text; functions and cycles fail.</summary>
    static private JsonNode? FromJs(JsEngine engine, JsValue value)
    {
        if (value.IsUndefined() || value.IsNull())
        {
            return null;
        }
        if (value is Function)
        {
            throw new PipeExpressionException("The result is a function, not a value");
        }

        var json = new JsonSerializer(engine).Serialize(value);
        return json.IsUndefined() ? null : JsonNode.Parse(json.AsString());
    }

    static private JsonArray ToArray(IEnumerable<JsonObject> items)
        => new(items.Select(i => (JsonNode)i.DeepClone()).ToArray());

    static private string ToText(JsonNode? value)
        => value switch
        {
            null => "",
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            _ => value.ToJsonString()
        };

    static private string Shorten(string text) => text.Length <= 80 ? text : text[..80] + "…";

    static private List<(bool IsExpression, string Text)> Parse(string template)
    {
        var segments = new List<(bool, string)>();
        var position = 0;

        while (position < template.Length)
        {
            var start = template.IndexOf(Open, position, StringComparison.Ordinal);
            if (start < 0)
            {
                segments.Add((false, template[position..]));
                break;
            }

            if (start > position)
            {
                segments.Add((false, template[position..start]));
            }

            var end = template.IndexOf(Close, start + Open.Length, StringComparison.Ordinal);
            if (end < 0)
            {
                throw new PipeExpressionException($"Unclosed expression in '{Shorten(template)}'");
            }

            segments.Add((true, template[(start + Open.Length)..end].Trim()));
            position = end + Close.Length;
        }

        return segments;
    }

    private sealed class Template(List<Segment> segments)
    {
        public List<Segment> Segments { get; } = segments;
        public bool HasExpression { get; } = segments.Any(s => s.IsExpression);
    }

    private sealed class Segment(bool isExpression, string text, PipeFastPath? path)
    {
        public bool IsExpression { get; } = isExpression;
        public string Text { get; } = text;
        public PipeFastPath? Path { get; } = path;
        public Prepared<Script>? Script { get; set; }
    }

    private enum SessionKind { Expression, Code }

    /// <summary>The idle engines of the scopes that share one input list, i.e. of one node run, and what they evaluated.</summary>
    private sealed class SessionPool(PipeJavaScriptEngine owner)
    {
        private readonly ConcurrentBag<Session> _idle = new();
        private int _javaScriptEvaluations;

        public int JavaScriptEvaluations => _javaScriptEvaluations;
        public string? FirstJavaScriptExpression { get; private set; }

        public void CountJavaScript(string expression)
        {
            if (Interlocked.Increment(ref _javaScriptEvaluations) == 1)
            {
                FirstJavaScriptExpression = expression;
            }
        }

        public Session Rent(SessionKind kind, CancellationToken cancellationToken)
        {
            // engines that don't fit go back; a node run uses one or two kinds, so the bag stays small
            var misfits = new List<Session>();
            Session? found = null;
            while (found is null && _idle.TryTake(out var session))
            {
                if (session.Kind == kind && session.CancellationToken == cancellationToken)
                {
                    found = session;
                }
                else
                {
                    misfits.Add(session);
                }
            }
            foreach (var misfit in misfits)
            {
                _idle.Add(misfit);
            }
            return found ?? owner.CreateSession(kind, cancellationToken);
        }

        public void Return(Session session) => _idle.Add(session);
    }

    /// <summary>
    /// An engine with the prelude. The host functions read the scope bound last, so a new item needs only
    /// <see cref="Bind"/>; values that are the same for a whole node run are set again only when they change.
    /// </summary>
    private sealed class Session : IDisposable
    {
        private PipeExpressionScope _scope = new();
        private Action<string>? _log;
        private JsValue? _json;
        private JsValue? _input;
        private JsValue? _set;
        private bool _bound;

        public Session(JsEngine engine, SessionKind kind, CancellationToken cancellationToken)
        {
            Engine = engine;
            Kind = kind;
            CancellationToken = cancellationToken;

            engine.SetValue("__json", new Func<JsValue>(() => _json ??= ToJs(engine, _scope.Json)));
            engine.SetValue("__setJson", new Action<JsValue>(value => _json = value));
            engine.SetValue("__var", new Func<string, string>(name =>
                _scope.Variables is { } variables && variables.TryGetValue(name, out var value)
                    ? value
                    : throw new PipeExpressionException($"Variable '{name}' is not defined in environment {_scope.Environment}")));
            engine.SetValue("__hasVar", new Func<string, bool>(name => _scope.Variables?.ContainsKey(name) == true));
            engine.SetValue("__varNames", new Func<JsValue>(() =>
                ToJs(engine, new JsonArray((_scope.Variables?.Keys ?? []).Order(StringComparer.Ordinal).Select(k => (JsonNode)JsonValue.Create(k)!).ToArray()))));
            // the input stays the same for all items of a node run, so it is converted once per engine, not per item
            engine.SetValue("__input", new Func<JsValue>(() => _input ??= ToJs(engine, ToArray(_scope.Input ?? []))));
            // the set is the same for all records of one set, so it is converted once per set and engine
            engine.SetValue("__set", new Func<JsValue>(() => _set ??= _scope.Set is null ? JsValue.Null : ToJs(engine, _scope.Set)));
            engine.SetValue("__nodeItems", new Func<string, JsValue>(name =>
                _scope.NodeItems?.Invoke(name) is { } items ? ToJs(engine, ToArray(items)) : JsValue.Undefined));
            engine.SetValue("__log", new Action<string>(message => _log?.Invoke(message)));
            engine.Execute(Prelude);
        }

        public JsEngine Engine { get; }
        public SessionKind Kind { get; }
        public CancellationToken CancellationToken { get; }

        public void Bind(PipeExpressionScope scope, Action<string>? log)
        {
            var previous = _scope;
            _scope = scope;
            _log = log;
            _json = null;

            if (!_bound || !ReferenceEquals(previous.Input, scope.Input))
            {
                _input = null;
            }
            if (!_bound || !ReferenceEquals(previous.Set, scope.Set))
            {
                _set = null;
            }
            if (!_bound || previous.WorkflowId != scope.WorkflowId || previous.WorkflowName != scope.WorkflowName)
            {
                Engine.SetValue("$workflow", ToJs(Engine, new JsonObject { ["id"] = scope.WorkflowId, ["name"] = scope.WorkflowName }));
            }
            if (!_bound || previous.ExecutionId != scope.ExecutionId)
            {
                Engine.SetValue("$execution", ToJs(Engine, new JsonObject { ["id"] = scope.ExecutionId }));
            }
            if (!_bound || previous.Environment != scope.Environment)
            {
                Engine.SetValue("$environment", scope.Environment);
            }
            Engine.SetValue("$itemIndex", scope.ItemIndex);
            Engine.SetValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            _bound = true;
        }

        /// <summary>Lets go of the item after an evaluation; the engine may wait in a pool for a while.</summary>
        public void Release()
        {
            _json = null;
            _log = null;
        }

        public void Dispose()
        {
            _json = null;
            _input = null;
            _set = null;
            _scope = new PipeExpressionScope();
            Engine.Dispose();
        }
    }
}
