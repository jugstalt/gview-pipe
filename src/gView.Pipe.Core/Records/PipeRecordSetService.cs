using gView.Pipe.Abstraction;
using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Expressions;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Core.Engine;
using gView.Pipe.Core.Expressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace gView.Pipe.Core.Records;

/// <summary>Record sets (ADR 0049): reading, writing and the expressions of nodes in set mode.</summary>
internal sealed class PipeRecordSetService : IPipeRecordSets
{
    /// <summary>Properties of a set item that belong to it alone; a new set made of it doesn't take them over.</summary>
    static private readonly HashSet<string> OwnProperties = ["type", "source", "provider", "query", "signature", "count", "fields", "preview"];

    private readonly IReadOnlyDictionary<string, IPipeRecordBinaryConverter> _converters;
    private readonly IReadOnlyDictionary<string, IPipeRecordSource> _sources;
    private readonly HashSet<string> _summaryKeys;
    private readonly ConditionalWeakTable<IPipeNodeContext, NodeState> _nodes = new();
    private readonly IDataProtector? _protector;
    // without data protection (no file store) query sets are signed with a key of this process
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    public PipeRecordSetService(IEnumerable<IPipeRecordBinaryConverter> converters, IEnumerable<IPipeRecordSource> sources,
        IDataProtectionProvider? dataProtection = null)
    {
        _protector = dataProtection?.CreateProtector("gView.Pipe.RecordSets.Query");
        _converters = converters.GroupBy(c => c.Type, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        _sources = sources.GroupBy(s => s.Provider, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        _summaryKeys = _converters.Values.Select(c => c.CreateSummary()).OfType<IPipeRecordBinarySummary>().SelectMany(s => s.Keys).ToHashSet(StringComparer.Ordinal);
    }

    #region sets

    public bool IsSet(PipeItem item)
        => item.Json["type"] is JsonValue type && type.TryGetValue<string>(out var text) && text == PipeRecordSets.Type;

    public bool AreSets(IReadOnlyList<PipeItem> items)
    {
        var sets = items.Count(IsSet);
        if (sets > 0 && sets < items.Count)
        {
            throw new PipeException("The input mixes record sets and items; turn one into the other with the Record Set node (To items, From items)");
        }
        return sets > 0;
    }

    public async IAsyncEnumerable<PipeRecord> ReadAsync(IPipeNodeContext context, IReadOnlyList<PipeItem> sets,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // the total comes when the sources have counted; the node doesn't wait for it
        long? total = null;
        _ = Task.Run(async () =>
        {
            try
            {
                total = await CountAsync(context, sets, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                context.Logger.LogDebug(ex, "The records of the sets could not be counted");
            }
        }, cancellationToken);

        var index = 0L;
        foreach (var set in sets)
        {
            await foreach (var (json, binary) in ReadSetAsync(context, set, cancellationToken))
            {
                if ((index & 1023) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    context.ReportProgress(new PipeNodeProgress(index, total, null));
                }
                yield return new PipeRecord(json) { Binary = binary, Set = set, Index = index++ };
            }
        }
        context.ReportProgress(new PipeNodeProgress(index, index, null));
    }

    private async IAsyncEnumerable<(JsonObject Json, Dictionary<string, PipeRecordBinary> Binary)> ReadSetAsync(IPipeNodeContext context, PipeItem set,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        switch (Source(set))
        {
            case "file":
                if (!set.Binary.TryGetValue(PipeRecordSets.BinaryName, out var reference))
                {
                    throw new PipeException("The record set has no records file; it belongs to an execution that has ended. Replay from the node that made it");
                }
                using (var reader = new PipeRecordFile.Reader(await context.BinaryStore.OpenReadAsync(reference, cancellationToken)))
                {
                    while (reader.Next() is { } record)
                    {
                        yield return record;
                    }
                }
                break;

            case "query":
                if (!IsSigned(set))
                {
                    throw new PipeException("The record set wasn't made by a node of gView.Pipe (or by one before a restart); its query isn't run. Replay from the node that made it");
                }
                await foreach (var record in SourceOf(set).ReadAsync(context, set, cancellationToken))
                {
                    yield return (record.Json, record.Binary);
                }
                break;

            default:
                throw new PipeException($"Unknown record set source '{Source(set)}'");
        }
    }

    public async Task<long?> CountAsync(IPipeNodeContext context, IReadOnlyList<PipeItem> sets, CancellationToken cancellationToken = default)
    {
        long total = 0;
        foreach (var set in sets)
        {
            long? count = Source(set) switch
            {
                // by the text: a value made from an int doesn't give a long
                "file" => set.Json["count"] is JsonValue value && long.TryParse(value.ToJsonString(), out var known) ? known : null,
                "query" when IsSigned(set) => await SourceOf(set).CountAsync(context, set, cancellationToken),
                _ => null
            };
            if (count is null)
            {
                return null;
            }
            total += count.Value;
        }
        return total;
    }

    public async Task<IPipeRecordSetWriter> CreateAsync(IPipeNodeContext context, IReadOnlyList<PipeItem>? from = null,
        PipeBinaryPlacement placement = PipeBinaryPlacement.Auto, CancellationToken cancellationToken = default)
    {
        var binary = await context.BinaryStore.CreateAsync(PipeRecordFile.FileName, PipeRecordFile.MimeType, placement, cancellationToken);
        var writer = new PipeRecordSetWriter(binary, _converters);
        if (from is { Count: > 0 })
        {
            writer.Fields = CommonFields(from);
            foreach (var (key, value) in from[0].Json)
            {
                if (!OwnProperties.Contains(key) && !_summaryKeys.Contains(key) && from.All(set => JsonNode.DeepEquals(set.Json[key], value)))
                {
                    writer.Properties[key] = value?.DeepClone();
                }
            }
        }
        return writer;
    }

    public PipeItem CreateQuerySet(string provider, JsonObject query, IEnumerable<PipeRecordField>? fields = null)
    {
        var json = new JsonObject
        {
            ["type"] = PipeRecordSets.Type,
            ["source"] = "query",
            ["provider"] = provider,
            ["query"] = query.DeepClone()
        };
        json["signature"] = Sign(provider, json["query"]!);
        if (fields is not null)
        {
            json["fields"] = FieldsToJson(fields);
        }
        return new PipeItem(json);
    }

    /// <summary>
    /// Signs provider and query of a set, so a set item made up of other data (e.g. a webhook body) can't run a query.
    /// With data protection the signature holds across restarts (replay), else as long as the process.
    /// </summary>
    private string Sign(string provider, JsonNode query)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(provider + "\n" + query.ToJsonString()));
        return _protector is not null
            ? _protector.Protect(Convert.ToBase64String(hash))
            : Convert.ToBase64String(HMACSHA256.HashData(_key, hash));
    }

    private bool IsSigned(PipeItem set)
    {
        if (set.Json["signature"] is not JsonValue value || !value.TryGetValue<string>(out var signature)
            || set.Json["provider"] is not JsonValue provider || !provider.TryGetValue<string>(out var name)
            || set.Json["query"] is not { } query)
        {
            return false;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(name + "\n" + query.ToJsonString()));
        if (_protector is not null)
        {
            try
            {
                return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(_protector.Unprotect(signature)), Encoding.ASCII.GetBytes(Convert.ToBase64String(hash)));
            }
            catch (CryptographicException)
            {
                return false;
            }
        }
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(signature), Encoding.ASCII.GetBytes(Convert.ToBase64String(HMACSHA256.HashData(_key, hash))));
    }

    public IPipeRecordSetOutputs CreateOutputs(IPipeNodeContext context, IReadOnlyList<PipeItem> from) => new PipeRecordSetOutputs(this, context, from);

    #endregion

    #region records and items

    public PipeItem ItemOf(IPipeNodeContext context, PipeRecord record)
    {
        if (record.Binary.Count == 0)
        {
            return new PipeItem(record.Json);
        }

        var state = State(context);
        JsonObject? json = null;
        foreach (var (name, binary) in record.Binary)
        {
            if (state.Mentions(name))
            {
                json ??= (JsonObject)record.Json.DeepClone();
                json[name] = _converters.TryGetValue(binary.Type, out var converter) ? converter.ToJson(binary.Data) : null;
            }
        }
        return new PipeItem(json ?? record.Json);
    }

    public PipeRecord RecordOf(IPipeNodeContext context, PipeItem item, PipeRecord original)
    {
        var json = item.Json;
        if (original.Binary.Count == 0 || !original.Binary.Keys.Any(json.ContainsKey))
        {
            return original.With(json);
        }

        var binaries = new Dictionary<string, PipeRecordBinary>(original.Binary);
        foreach (var (name, binary) in original.Binary)
        {
            if (!json.TryGetPropertyValue(name, out var value))
            {
                continue;
            }
            json.Remove(name);

            if (!_converters.TryGetValue(binary.Type, out var converter))
            {
                // without a converter the field was null for expressions; null again means unchanged
                if (value is null)
                {
                    continue;
                }
                throw new PipeException($"The binary field '{name}' has the type {binary.Type}, which no plugin converts; it can't be assigned");
            }
            if (JsonNode.DeepEquals(value, converter.ToJson(binary.Data)))
            {
                continue;
            }
            if (converter.FromJson(value) is { } data)
            {
                binaries[name] = binary with { Data = data };
            }
            else
            {
                binaries.Remove(name);
            }
        }
        return new PipeRecord(json) { Binary = binaries, Set = original.Set, Index = original.Index };
    }

    public PipeItem ToItem(PipeRecord record)
    {
        var json = (JsonObject)record.Json.DeepClone();
        foreach (var (name, binary) in record.Binary)
        {
            json[name] = _converters.TryGetValue(binary.Type, out var converter) ? converter.ToJson(binary.Data) : null;
        }
        return new PipeItem(json);
    }

    public PipeRecord FromItem(PipeItem item, IReadOnlyDictionary<string, string>? binaryFields = null)
    {
        var json = (JsonObject)item.Json.DeepClone();
        var record = new PipeRecord(json);
        foreach (var (name, type) in binaryFields ?? new Dictionary<string, string>())
        {
            if (!_converters.TryGetValue(type, out var converter))
            {
                throw new PipeException($"No plugin converts binary fields of the type '{type}' (field '{name}')");
            }
            if (json.TryGetPropertyValue(name, out var value))
            {
                json.Remove(name);
                if (converter.FromJson(value) is { } data)
                {
                    record.Binary[name] = new PipeRecordBinary(type, data);
                }
            }
        }
        return record;
    }

    #endregion

    #region expressions

    public TParameters GetParameters<TParameters>(IPipeNodeContext context, PipeRecord record, PipeItem? item = null)
        where TParameters : class, new()
    {
        var state = State(context);
        if (!state.HasExpressions)
        {
            lock (state)
            {
                if (!state.Parameters.TryGetValue(typeof(TParameters), out var parameters))
                {
                    state.Parameters[typeof(TParameters)] = parameters = context.GetParameters<TParameters>();
                }
                return (TParameters)parameters;
            }
        }

        item ??= ItemOf(context, record);
        return context is PipeNodeContext nodeContext
            ? PipeParameterResolver.Resolve<TParameters>(context.RawParameters, nodeContext.Evaluator, CreateExpressionScope(context, record, item))
            : context.GetParameters<TParameters>(item, ItemIndex(record));
    }

    public PipeExpressionScope CreateExpressionScope(IPipeNodeContext context, PipeRecord record, PipeItem? item = null)
    {
        item ??= ItemOf(context, record);
        return context is PipeNodeContext nodeContext
            ? nodeContext.CreateExpressionScope(item, ItemIndex(record), record.Set?.Json)
            : context.CreateExpressionScope(item, ItemIndex(record));
    }

    static private int ItemIndex(PipeRecord record) => (int)Math.Min(record.Index, int.MaxValue);

    private NodeState State(IPipeNodeContext context) => _nodes.GetValue(context, c => new NodeState(c.RawParameters));

    /// <summary>What the parameters of one node run need for the records, worked out once.</summary>
    private sealed class NodeState
    {
        private readonly List<string> _expressions;
        private readonly Dictionary<string, bool> _mentions = new(StringComparer.Ordinal);

        public NodeState(JsonObject parameters)
        {
            _expressions = Strings(parameters).Where(s => s.Contains("{{", StringComparison.Ordinal)).ToList();
        }

        public bool HasExpressions => _expressions.Count > 0;

        /// <summary>Parameters without expressions, read once per type.</summary>
        public Dictionary<Type, object> Parameters { get; } = new();

        /// <summary>Whether an expression mentions a binary field; only then the field is converted for it.</summary>
        public bool Mentions(string name)
        {
            lock (_mentions)
            {
                if (!_mentions.TryGetValue(name, out var mentions))
                {
                    _mentions[name] = mentions = _expressions.Any(e => e.Contains(name, StringComparison.Ordinal));
                }
                return mentions;
            }
        }

        static private IEnumerable<string> Strings(JsonNode? node) => node switch
        {
            JsonObject json => json.SelectMany(p => Strings(p.Value)),
            JsonArray array => array.SelectMany(Strings),
            JsonValue value when value.TryGetValue<string>(out var text) => [text],
            _ => []
        };
    }

    #endregion

    #region helpers

    static private string? Source(PipeItem set) => set.Json["source"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private IPipeRecordSource SourceOf(PipeItem set)
    {
        var provider = set.Json["provider"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        return provider is not null && _sources.TryGetValue(provider, out var source)
            ? source
            : throw new PipeException($"No plugin reads record sets of the provider '{provider}'; is its plugin installed?");
    }

    /// <summary>The schema the sets agree on, or null.</summary>
    static public IList<PipeRecordField>? CommonFields(IReadOnlyList<PipeItem> sets)
    {
        if (sets.Count == 0 || sets[0].Json["fields"] is not JsonArray first || sets.Any(s => !JsonNode.DeepEquals(s.Json["fields"], first)))
        {
            return null;
        }
        return first.OfType<JsonObject>()
            .Select(f => new PipeRecordField(f["name"]?.GetValue<string>() ?? "", f["type"]?.GetValue<string>()))
            .Where(f => f.Name.Length > 0)
            .ToList();
    }

    static public JsonArray FieldsToJson(IEnumerable<PipeRecordField> fields)
        => new(fields.Select(f => (JsonNode?)new JsonObject { ["name"] = f.Name, ["type"] = f.Type }).ToArray());

    #endregion
}
