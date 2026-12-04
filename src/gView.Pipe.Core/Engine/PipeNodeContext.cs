using gView.Pipe.Abstraction;
using gView.Pipe.Abstraction.Credentials;
using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Execution;
using gView.Pipe.Abstraction.Triggers;
using gView.Pipe.Abstraction.Expressions;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Abstraction.Secrets;
using gView.Pipe.Abstraction.Storage;
using gView.Pipe.Abstraction.Variables;
using gView.Pipe.Abstraction.Workflows;
using gView.Pipe.Core.Expressions;
using gView.Pipe.Core.Options;
using gView.Pipe.Core.Secrets;
using Microsoft.Extensions.Options;
using gView.Pipe.Abstraction.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace gView.Pipe.Core.Engine;

internal sealed class PipeNodeContext : IPipeNodeContext
{
    /// <summary>Progress reports passed on per node run at most this often (ADR 0048).</summary>
    static public readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(500);

    private readonly PipeExecutionState _state;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<PipeItem>> _inputs;
    private readonly Action<PipeNodeProgress>? _progress;
    private readonly Lock _progressLock = new();
    // when the last report went out; long before the node started, so the first one goes at once
    private long _lastProgress = System.Environment.TickCount64 - 60_000;

    public PipeNodeContext(
        PipeExecutionState state,
        PipeWorkflowNode node,
        JsonObject parameters,
        IReadOnlyDictionary<string, IReadOnlyList<PipeItem>> inputs,
        IServiceProvider services,
        ILogger logger,
        Action<PipeNodeProgress>? progress = null)
    {
        _state = state;
        _inputs = inputs;
        _progress = progress;
        ExpressionInput = PipeExecutionState.InputView(GetInput());
        NodeId = node.Id;
        NodeName = node.Name;
        ErrorMode = node.Settings.OnError;
        RawParameters = parameters;
        Services = services;
        Logger = logger;
    }

    public string WorkflowId => _state.Workflow.Id;
    public string WorkflowName => _state.Workflow.Name;
    public string ExecutionId => _state.Execution.Id;
    public string Environment => _state.Execution.Environment;
    public PipeResolvedVariables Variables => _state.Variables;
    public string NodeId { get; }
    public string NodeName { get; }
    public JsonObject RawParameters { get; }
    public IReadOnlyCollection<string> InputPorts => _inputs.Keys.ToList();
    public IPipeBinaryStore BinaryStore => _state.BinaryStore;
    public ILogger Logger { get; }
    public IServiceProvider Services { get; }

    /// <summary>
    /// Passes a report on at most every <see cref="ProgressInterval"/>; a report in between is held and the latest of
    /// them goes out when the interval is over, so the last word of a node before a long step isn't lost.
    /// </summary>
    public void ReportProgress(PipeNodeProgress progress)
    {
        if (_progress is null)
        {
            return;
        }
        lock (_progressLock)
        {
            var wait = _lastProgress + (long)ProgressInterval.TotalMilliseconds - System.Environment.TickCount64;
            if (wait > 0)
            {
                var scheduled = _heldProgress is not null;
                _heldProgress = progress;
                if (!scheduled)
                {
                    _ = SendHeldAsync(wait);
                }
                return;
            }
            _lastProgress = System.Environment.TickCount64;
        }
        _progress(progress);
    }

    private PipeNodeProgress? _heldProgress;

    private async Task SendHeldAsync(long delay)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(delay));
        PipeNodeProgress? held;
        lock (_progressLock)
        {
            held = _heldProgress;
            _heldProgress = null;
            _lastProgress = System.Environment.TickCount64;
        }
        if (held is not null && !Finished)
        {
            _progress!(held);
        }
    }

    /// <summary>Set by the engine when the node run ended: held reports are dropped then.</summary>
    public bool Finished { get; set; }

    public IReadOnlyList<PipeItem> GetInput(string port = PipePorts.Main)
        => _inputs.TryGetValue(port, out var items) ? items : [];

    public TParameters GetParameters<TParameters>(PipeItem? item = null, int itemIndex = 0)
        where TParameters : class, new()
        => PipeParameterResolver.Resolve<TParameters>(RawParameters, _state.Evaluator, CreateExpressionScope(item, itemIndex));

    public JsonNode? Evaluate(string template, PipeItem? item = null, int itemIndex = 0)
        => _state.Evaluator.Evaluate(template, CreateExpressionScope(item, itemIndex));

    public PipeExpressionScope CreateExpressionScope(PipeItem? item = null, int itemIndex = 0)
        => _state.CreateScope(item, itemIndex, ExpressionInput);

    /// <summary>The scope of a record of a record set: <c>$set</c> is the set item (ADR 0049).</summary>
    public PipeExpressionScope CreateExpressionScope(PipeItem item, int itemIndex, JsonObject? set)
        => _state.CreateScope(item, itemIndex, ExpressionInput, set);

    public PipeNodeErrorMode ErrorMode { get; }

    /// <summary>The evaluator of the execution, for the parameters of records.</summary>
    public IPipeExpressionEvaluator Evaluator => _state.Evaluator;

    /// <summary>
    /// <c>$input</c> of all scopes of this node run: one list, so their evaluations share script engines and are
    /// counted together (ADR 0046).
    /// </summary>
    public IReadOnlyList<JsonObject> ExpressionInput { get; }

    public async Task<PipeCredential> GetCredentialAsync(string credentialId, CancellationToken cancellationToken = default)
    {
        var store = Services.GetRequiredService<IPipeCredentialStore>();
        var credential = await store.GetAsync(credentialId, cancellationToken)
                         ?? throw new PipeException($"Credential '{credentialId}' not found (node '{NodeName}')");

        // fields that stand for a secret of an external source are read now (ADR 0033)
        foreach (var value in await PipeCredentialSecrets.ResolveAsync(credential, Services.GetRequiredService<IPipeSecretResolver>(), cancellationToken))
        {
            _state.Variables.AddSecretValue(value);
        }
        return credential;
    }

    public async Task<TData> GetCredentialAsync<TData>(string credentialId, CancellationToken cancellationToken = default)
        where TData : class, new()
    {
        var credential = await GetCredentialAsync(credentialId, cancellationToken);
        return credential.Data.Deserialize<TData>(PipeJson.Options) ?? new TData();
    }

    public async Task<PipeExecution> ExecuteWorkflowAsync(string workflowId, IReadOnlyList<PipeItem> items, CancellationToken cancellationToken = default)
    {
        var execution = _state.Execution;
        var maxDepth = Services.GetRequiredService<IOptions<PipeCoreOptions>>().Value.MaxSubWorkflowDepth;
        if (execution.Depth >= maxDepth)
        {
            throw new PipeException($"Sub-workflows are nested more than {maxDepth} levels deep; is a workflow calling itself?");
        }

        var workflow = await Services.GetRequiredService<IPipeWorkflowStore>().GetAsync(workflowId, cancellationToken)
            ?? throw new PipeException($"Workflow '{workflowId}' not found");
        var entry = PipeEntryNodes.Find<IPipeSubWorkflowTrigger>(workflow, Services.GetRequiredService<IPipeNodeRegistry>())
            ?? throw new PipeException($"Workflow '{workflow.Name}' has no Execute Workflow Trigger");

        var request = new PipeExecutionRequest
        {
            Mode = PipeExecutionMode.SubWorkflow,
            // a test run must not reach production data through a sub-workflow
            Environment = execution.Environment,
            StartNodeId = entry.Id,
            InputItems = items,
            ParentExecutionId = execution.Id,
            ParentWorkflowId = execution.WorkflowId,
            Depth = execution.Depth + 1,
            BinaryStore = BinaryStore
        };

        return await Services.GetRequiredService<IPipeWorkflowRunner>().RunAsync(workflow, request, cancellationToken)
            ?? throw new PipeException($"Workflow '{workflow.Name}' is already running {workflow.Settings.MaxConcurrentRuns} time(s); raise its max concurrent runs to call it in parallel");
    }
}
