using gView.Pipe.Abstraction;
using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Execution;
using gView.Pipe.Abstraction.Expressions;
using gView.Pipe.Abstraction.Nodes;
using gView.Pipe.Abstraction.Variables;
using gView.Pipe.Abstraction.Workflows;
using gView.Pipe.Core.Expressions;
using gView.Pipe.Core.Options;
using gView.Pipe.Core.Variables;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json.Nodes;

namespace gView.Pipe.Core.Engine;

using PortItems = IReadOnlyDictionary<string, IReadOnlyList<PipeItem>>;

/// <summary>
/// Executes a workflow as a DAG. A node starts once all of its active (reachable) predecessors finished;
/// independent branches run in parallel. Nodes without input items are skipped unless they are start
/// nodes or have <see cref="PipeNodeSettings.AlwaysExecute"/>.
/// </summary>
internal sealed class PipeEngine : IPipeEngine
{
    static private readonly PortItems NoOutputs = new Dictionary<string, IReadOnlyList<PipeItem>>();

    private readonly IPipeNodeRegistry _registry;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IPipeExpressionEvaluator _evaluator;
    private readonly IEnumerable<IPipeExecutionObserver> _observers;
    private readonly IPipeEnvironments _environments;
    private readonly ILoggerFactory _loggerFactory;
    private readonly PipeCoreOptions _options;
    private readonly ILogger _logger;

    public PipeEngine(
        IPipeNodeRegistry registry,
        IServiceScopeFactory scopeFactory,
        IPipeExpressionEvaluator evaluator,
        IEnumerable<IPipeExecutionObserver> observers,
        IPipeEnvironments environments,
        ILoggerFactory loggerFactory,
        IOptions<PipeCoreOptions> options)
    {
        _registry = registry;
        _scopeFactory = scopeFactory;
        _evaluator = evaluator;
        _observers = observers;
        _environments = environments;
        _loggerFactory = loggerFactory;
        _options = options.Value;
        _logger = loggerFactory.CreateLogger<PipeEngine>();
    }

    public async Task<PipeExecution> ExecuteAsync(PipeWorkflow workflow, PipeExecutionRequest? request = null, CancellationToken cancellationToken = default)
    {
        request ??= new PipeExecutionRequest();
        var environment = request.Environment is { Length: > 0 } requested
            ? PipeEnvironments.Normalize(requested)
            : (await _environments.ResolveAsync(workflow, cancellationToken)).Name;

        var execution = new PipeExecution
        {
            Id = request.ExecutionId ?? Guid.NewGuid().ToString("N"),
            WorkflowId = workflow.Id,
            WorkflowName = workflow.Name,
            Mode = request.Mode,
            Environment = environment,
            ParentExecutionId = request.ParentExecutionId,
            ParentWorkflowId = request.ParentWorkflowId,
            Depth = request.Depth,
            ReplayOfExecutionId = request.ReplayOf?.Id,
            StartedBy = request.StartedBy,
            Status = PipeExecutionStatus.Running,
            StartedAt = DateTimeOffset.UtcNow
        };
        var observer = new PipeCompositeExecutionObserver(_observers, request.Observer, _logger);

        await observer.OnExecutionStartedAsync(execution);
        var variables = PipeResolvedVariables.Empty;

        try
        {
            variables = await _environments.ResolveVariablesAsync(workflow, environment, cancellationToken);
            var graph = PipeWorkflowGraph.Build(workflow);
            var startNodeIds = ResolveStartNodes(graph, request);

            // a caller's store (sub-workflow) stays open; it belongs to the caller
            await using var ownStore = request.BinaryStore is null ? new PipeExecutionBinaryStore(_options.BinaryMemoryThreshold, _options.TempPath) : null;
            var binaryStore = request.BinaryStore ?? ownStore!;
            foreach (var (id, content) in request.BinaryContent ?? new Dictionary<string, byte[]>())
            {
                if (ownStore is null)
                {
                    throw new PipeException("Binary content can't be added to a caller's binary store");
                }
                await ownStore.AddAsync(id, content, cancellationToken);
            }
            await using var scope = _scopeFactory.CreateAsyncScope();

            var state = new PipeExecutionState(workflow, execution, graph, binaryStore, _evaluator, variables);
            await RunGraphAsync(state, startNodeIds, request, scope.ServiceProvider, observer, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            execution.Status = PipeExecutionStatus.Canceled;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Execution {ExecutionId} of workflow {WorkflowName} failed", execution.Id, workflow.Name);
            execution.Status = PipeExecutionStatus.Error;
            execution.Error ??= ex.Message;
        }
        finally
        {
            execution.FinishedAt = DateTimeOffset.UtcNow;
            execution.Error = PipeSecretMask.Apply(execution.Error, variables);
        }

        await observer.OnExecutionFinishedAsync(execution);
        return execution;
    }

    static private HashSet<string> ResolveStartNodes(PipeWorkflowGraph graph, PipeExecutionRequest request)
    {
        if (request.TargetNodeId is not null && !graph.Nodes.ContainsKey(request.TargetNodeId))
        {
            throw new PipeException($"Target node '{request.TargetNodeId}' not found");
        }

        if (request.StartNodeId is not null)
        {
            return graph.Nodes.ContainsKey(request.StartNodeId)
                ? [request.StartNodeId]
                : throw new PipeException($"Start node '{request.StartNodeId}' not found");
        }

        var roots = graph.Roots.ToHashSet();
        if (request.TargetNodeId is not null)
        {
            roots.IntersectWith(graph.AncestorsOf(request.TargetNodeId));
        }
        if (request.ReplayOf is { } replayed)
        {
            // only the trigger that fired in the replayed run, not every trigger of the workflow
            var ranBefore = roots.Where(replayed.NodeRuns.ContainsKey).ToHashSet();
            if (ranBefore.Count > 0)
            {
                roots = ranBefore;
            }
        }
        return roots.Count > 0 ? roots : throw new PipeException("Workflow has no start node");
    }

    /// <summary>Nodes of a replay that take their stored outputs: the start nodes, or all but the replay node and its downstream nodes.</summary>
    static private HashSet<string> ResolveReplayedNodes(PipeWorkflowGraph graph, HashSet<string> startNodeIds, PipeExecutionRequest request)
    {
        if (request.ReplayOf is null)
        {
            return [];
        }
        if (request.ReplayFromNodeId is not { } fromNodeId)
        {
            return [.. startNodeIds];
        }
        if (!graph.Nodes.ContainsKey(fromNodeId))
        {
            throw new PipeException($"Node '{fromNodeId}' to replay from not found");
        }

        var rerun = graph.ReachableFrom([fromNodeId]);
        return graph.Nodes.Keys.Where(id => !rerun.Contains(id)).ToHashSet();
    }

    /// <summary>The stored outputs of a node in a replay, or null when it has none (it then runs).</summary>
    static private PortItems? ReplayedOutputs(PipeExecutionRequest request, HashSet<string> replayedNodeIds, string nodeId)
    {
        if (!replayedNodeIds.Contains(nodeId)
            || request.ReplayOf?.NodeRuns.GetValueOrDefault(nodeId) is not { Outputs: { } outputs, Status: PipeNodeRunStatus.Success or PipeNodeRunStatus.Skipped or PipeNodeRunStatus.Disabled } run)
        {
            return null;
        }

        // replaying with silently missing items would be worse than no replay (ADR 0045)
        if (outputs.Keys.FirstOrDefault(run.IsOutputTruncated) is { } port)
        {
            throw new PipeException($"The execution saved only {outputs[port].Count} of {run.OutputCounts[port]} items of '{run.NodeName}', so it can't be replayed from there; raise Items saved per port of the workflow for replays of large runs");
        }
        return outputs.ToDictionary(p => p.Key, p => (IReadOnlyList<PipeItem>)p.Value.Select(i => i.Clone()).ToList());
    }

    /// <summary>Nodes that take part in the run: reachable from the start nodes and, for "run to here", leading to the target.</summary>
    static private HashSet<string> ResolveActiveNodes(PipeWorkflowGraph graph, HashSet<string> startNodeIds, PipeExecutionRequest request)
    {
        var active = graph.ReachableFrom(startNodeIds);
        if (request.TargetNodeId is not null)
        {
            active.IntersectWith(graph.AncestorsOf(request.TargetNodeId));
            if (!active.Contains(request.TargetNodeId))
            {
                throw new PipeException($"Node '{graph.Nodes[request.TargetNodeId].Name}' can't be reached from the start node");
            }
        }
        return active;
    }

    /// <summary>Pin data counts in manual runs only, so a triggered run never works with test data.</summary>
    static private PortItems? PinnedOutputs(PipeExecutionState state, PipeExecutionRequest request, string nodeId)
        => request.Mode == PipeExecutionMode.Manual && state.Workflow.PinData?.GetValueOrDefault(nodeId) is { } pinned
            ? pinned.ToDictionary(p => p.Key, p => (IReadOnlyList<PipeItem>)p.Value.Select(i => i.Clone()).ToList())
            : null;

    private async Task RunGraphAsync(
        PipeExecutionState state,
        HashSet<string> startNodeIds,
        PipeExecutionRequest request,
        IServiceProvider services,
        IPipeExecutionObserver observer,
        CancellationToken cancellationToken)
    {
        var graph = state.Graph;
        var reachable = ResolveActiveNodes(graph, startNodeIds, request);
        var replayedNodeIds = ResolveReplayedNodes(graph, startNodeIds, request);
        var limits = PipeExecutionData.Limits(state.Workflow.Settings, _options.Executions);
        var pending = new HashSet<string>(reachable);
        var running = new Dictionary<Task<NodeOutcome>, string>();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        try
        {
            while (pending.Count > 0 || running.Count > 0)
            {
                bool progressed;
                do
                {
                    progressed = false;
                    foreach (var nodeId in pending.ToList())
                    {
                        var predecessors = graph.Incoming[nodeId].Select(c => c.SourceNodeId).Where(reachable.Contains);
                        if (!predecessors.All(state.Outputs.ContainsKey))
                        {
                            continue;
                        }

                        pending.Remove(nodeId);
                        progressed = true;

                        var node = graph.Nodes[nodeId];
                        var isStart = startNodeIds.Contains(nodeId);
                        var inputs = isStart ? StartInputs(request) : CollectInputs(state, nodeId, reachable);
                        var run = new PipeNodeRun { NodeId = node.Id, NodeName = node.Name };
                        RecordInputs(run, inputs, limits);
                        state.Execution.NodeRuns[nodeId] = run;

                        if (node.Disabled)
                        {
                            var passThrough = new Dictionary<string, IReadOnlyList<PipeItem>> { [PipePorts.Main] = inputs.Values.SelectMany(i => i).ToList() };
                            state.Outputs[nodeId] = passThrough;
                            await FinishRunAsync(state, run, PipeNodeRunStatus.Disabled, passThrough, observer);
                        }
                        else if ((PinnedOutputs(state, request, nodeId) ?? ReplayedOutputs(request, replayedNodeIds, nodeId)) is { } pinned)
                        {
                            run.Pinned = true;
                            if (request.ReplayOf is not null)
                            {
                                run.Logs.Add(new PipeLogEntry(DateTimeOffset.UtcNow, LogLevel.Information, "Output taken from the replayed execution"));
                                if (pinned.Values.Any(items => items.Any(i => i.Binary.Count > 0)))
                                {
                                    run.Logs.Add(new PipeLogEntry(DateTimeOffset.UtcNow, LogLevel.Warning,
                                        "The stored items reference binaries that are no longer available; nodes reading them will fail"));
                                }
                            }
                            state.Outputs[nodeId] = pinned;
                            await FinishRunAsync(state, run, PipeNodeRunStatus.Success, pinned, observer);
                        }
                        else if (!isStart && !node.Settings.AlwaysExecute && inputs.Values.All(i => i.Count == 0))
                        {
                            state.Outputs[nodeId] = NoOutputs;
                            await FinishRunAsync(state, run, PipeNodeRunStatus.Skipped, NoOutputs, observer);
                        }
                        else
                        {
                            running.Add(RunNodeAsync(state, node, run, inputs, services, observer, cts.Token), nodeId);
                        }
                    }
                }
                while (progressed);

                if (running.Count == 0)
                {
                    if (pending.Count > 0)
                    {
                        throw new PipeException($"Nodes could not be scheduled: {string.Join(", ", pending)}");
                    }
                    break;
                }

                var finished = await Task.WhenAny(running.Keys);
                var finishedNodeId = running[finished];
                running.Remove(finished);

                var outcome = await finished;
                if (outcome.StopExecution)
                {
                    state.Execution.Status = PipeExecutionStatus.Error;
                    state.Execution.Error = $"{graph.Nodes[finishedNodeId].Name}: {outcome.Error}";
                    state.Execution.ErrorNodeId = finishedNodeId;
                    return;
                }

                state.Outputs[finishedNodeId] = outcome.Outputs;
            }

            state.Execution.Status = PipeExecutionStatus.Success;
        }
        finally
        {
            if (running.Count > 0)
            {
                await cts.CancelAsync();
                try
                {
                    await Task.WhenAll(running.Keys);
                }
                catch (OperationCanceledException) { }
            }

            foreach (var run in state.Execution.NodeRuns.Values.Where(r => r.Status is PipeNodeRunStatus.Running or PipeNodeRunStatus.Waiting))
            {
                run.Status = PipeNodeRunStatus.Canceled;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private async Task<NodeOutcome> RunNodeAsync(
        PipeExecutionState state,
        PipeWorkflowNode node,
        PipeNodeRun run,
        PortItems inputs,
        IServiceProvider services,
        IPipeExecutionObserver observer,
        CancellationToken cancellationToken)
    {
        // let the scheduling loop continue before the node does any (possibly synchronous) work
        await Task.Yield();

        run.Status = PipeNodeRunStatus.Running;
        run.StartedAt = DateTimeOffset.UtcNow;
        await observer.OnNodeStartedAsync(state.Execution, run);

        var settings = node.Settings;
        var descriptor = _registry.Find(node.Type);
        var runLogger = new PipeNodeRunLogger(descriptor is null ? _logger : _loggerFactory.CreateLogger(descriptor.NodeType),
            entry => _ = observer.OnNodeLogAsync(state.Execution, run, entry),
            message => PipeSecretMask.Apply(message, state.Variables));
        Exception? lastError;

        try
        {
            if (descriptor is null)
            {
                throw new PipeException($"Unknown node type {node.Type}. Is the plugin installed?");
            }

            var attempt = 0;
            while (true)
            {
                run.Attempts = attempt + 1;
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                if (settings.TimeoutSeconds > 0)
                {
                    timeoutCts.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
                }

                try
                {
                    var outputs = await ExecuteNodeAsync(state, node, descriptor, inputs, services, runLogger, ProgressOf(state, run, observer), timeoutCts.Token);
                    await FinishRunAsync(state, run, PipeNodeRunStatus.Success, outputs, observer, runLogger);
                    return new NodeOutcome(outputs, false, null);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
                {
                    lastError = new TimeoutException($"Timed out after {settings.TimeoutSeconds}s");
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }

                if (++attempt > settings.RetryCount)
                {
                    break;
                }

                var delay = settings.RetryDelayFor(attempt);
                runLogger.LogWarning("Node {NodeName}: attempt {Attempt} failed, retrying in {Delay} ms: {Error}",
                    node.Name, attempt, delay, lastError.Message);
                if (delay > 0)
                {
                    await Task.Delay(delay, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            runLogger.LogWarning("Node {NodeName}: canceled", node.Name);
            run.Status = PipeNodeRunStatus.Canceled;
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.Logs = runLogger.Snapshot();
            await observer.OnNodeFinishedAsync(state.Execution, run);
            throw;
        }
        catch (Exception ex)
        {
            lastError = ex;
        }

        return await HandleFailureAsync(state, node, run, inputs, lastError, observer, runLogger);
    }

    /// <summary>Progress of a running node onto its run and to the observers (ADR 0048); the context throttles it.</summary>
    static private Action<PipeNodeProgress> ProgressOf(PipeExecutionState state, PipeNodeRun run, IPipeExecutionObserver observer)
        => progress =>
        {
            if (run.Status != PipeNodeRunStatus.Running)
            {
                return;
            }
            run.Progress = progress;
            _ = observer.OnNodeProgressAsync(state.Execution, run, progress);
        };

    private async Task<PortItems> ExecuteNodeAsync(
        PipeExecutionState state,
        PipeWorkflowNode node,
        PipeNodeDescriptor descriptor,
        PortItems inputs,
        IServiceProvider services,
        ILogger logger,
        Action<PipeNodeProgress> progress,
        CancellationToken cancellationToken)
    {
        var instance = (IPipeNode)ActivatorUtilities.CreateInstance(services, descriptor.NodeType);
        try
        {
            var parameters = (JsonObject)node.Parameters.DeepClone();
            if (instance is IPipeNodeMigration migration && node.TypeVersion < descriptor.Version)
            {
                parameters = migration.MigrateParameters(node.TypeVersion, parameters);
            }

            var context = new PipeNodeContext(state, node, parameters, inputs, services, logger, progress);
            try
            {
                var result = await instance.ExecuteAsync(context, cancellationToken);
                return result.Outputs;
            }
            finally
            {
                context.Finished = true;
                WarnOfManyEvaluations(state, context, logger);
            }
        }
        finally
        {
            switch (instance)
            {
                case IAsyncDisposable asyncDisposable:
                    await asyncDisposable.DisposeAsync();
                    break;
                case IDisposable disposable:
                    disposable.Dispose();
                    break;
            }
        }
    }

    private async Task<NodeOutcome> HandleFailureAsync(
        PipeExecutionState state,
        PipeWorkflowNode node,
        PipeNodeRun run,
        PortItems inputs,
        Exception error,
        IPipeExecutionObserver observer,
        PipeNodeRunLogger runLogger)
    {
        runLogger.LogError("Node {NodeName} failed: {Error}", node.Name, error.Message);
        run.Error = PipeSecretMask.Apply(error.Message, state.Variables);

        // a node may hand over result items for the failure paths; otherwise its input items go on
        var inputItems = error is PipeNodeException { Items: var results }
            ? results
            : inputs.TryGetValue(PipePorts.Main, out var main) ? main : inputs.Values.SelectMany(i => i).ToList();

        PortItems? outputs = node.Settings.OnError switch
        {
            PipeNodeErrorMode.Continue => new Dictionary<string, IReadOnlyList<PipeItem>> { [PipePorts.Main] = inputItems },
            PipeNodeErrorMode.ErrorOutput => new Dictionary<string, IReadOnlyList<PipeItem>> { [PipePorts.Error] = ToErrorItems(inputItems, error) },
            _ => null
        };

        await FinishRunAsync(state, run, PipeNodeRunStatus.Error, outputs ?? NoOutputs, observer, runLogger);

        return outputs is null
            ? new NodeOutcome(NoOutputs, true, error.Message)
            : new NodeOutcome(outputs, false, error.Message);
    }

    /// <summary>Points at the expressions that made a node slow over many items (ADR 0046).</summary>
    private void WarnOfManyEvaluations(PipeExecutionState state, PipeNodeContext context, ILogger logger)
    {
        var threshold = _options.Scripts.ManyEvaluationsWarning;
        if (threshold <= 0 || state.Evaluator is not PipeJavaScriptEngine javaScript)
        {
            return;
        }

        var (count, first) = javaScript.JavaScriptEvaluations(context.ExpressionInput);
        if (count > threshold)
        {
            logger.LogWarning(
                "{Count:N0} expressions ran as JavaScript, e.g. {{{{ {Expression} }}}}. Plain references such as {{{{ $json.properties.name }}}} are read without JavaScript and are much faster with many items",
                count, first);
        }
    }

    static private List<PipeItem> ToErrorItems(IReadOnlyList<PipeItem> items, Exception error)
    {
        var errorItems = items.Count > 0 ? items.Select(i => i.Clone()).ToList() : [new PipeItem()];
        foreach (var item in errorItems)
        {
            item.Json["error"] = new JsonObject
            {
                ["message"] = error.Message,
                ["type"] = error.GetType().Name
            };
        }
        return errorItems;
    }

    static private async Task FinishRunAsync(
        PipeExecutionState state,
        PipeNodeRun run,
        PipeNodeRunStatus status,
        PortItems outputs,
        IPipeExecutionObserver observer,
        PipeNodeRunLogger? runLogger = null)
    {
        run.Status = status;
        run.Progress = null;
        run.StartedAt ??= DateTimeOffset.UtcNow;
        run.FinishedAt = DateTimeOffset.UtcNow;
        run.Outputs = outputs.ToDictionary(p => p.Key, p => p.Value.ToList());
        run.OutputCounts = outputs.ToDictionary(p => p.Key, p => p.Value.Count);
        if (runLogger is not null)
        {
            run.Logs = runLogger.Snapshot();
        }
        await observer.OnNodeFinishedAsync(state.Execution, run);
    }

    /// <summary>
    /// A snapshot, because nodes may change the items they received; only of the items the execution would store
    /// (ADR 0045), so a large run doesn't keep a copy of every node's inputs (ADR 0046).
    /// </summary>
    static private void RecordInputs(PipeNodeRun run, PortItems inputs, (int MaxItems, long MaxBytes) limits)
    {
        run.Inputs = inputs.ToDictionary(p => p.Key, p => PipeExecutionData.LimitedClone(p.Value, limits.MaxItems, limits.MaxBytes));
        run.InputCounts = inputs.ToDictionary(p => p.Key, p => p.Value.Count);
    }

    static private PortItems StartInputs(PipeExecutionRequest request)
        => new Dictionary<string, IReadOnlyList<PipeItem>>
        {
            [PipePorts.Main] = (request.InputItems ?? [new PipeItem()]).Select(i => i.Clone()).ToList()
        };

    /// <summary>
    /// Items of all incoming connections from active predecessors, grouped by target port.
    /// Items are cloned so branches can't affect each other.
    /// </summary>
    static private PortItems CollectInputs(PipeExecutionState state, string nodeId, HashSet<string> reachable)
    {
        var inputs = new Dictionary<string, List<PipeItem>>();

        foreach (var connection in state.Graph.Incoming[nodeId].Where(c => reachable.Contains(c.SourceNodeId)))
        {
            if (!inputs.TryGetValue(connection.TargetPort, out var items))
            {
                inputs[connection.TargetPort] = items = new List<PipeItem>();
            }

            if (state.Outputs[connection.SourceNodeId].TryGetValue(connection.SourcePort, out var sourceItems))
            {
                items.AddRange(sourceItems.Select(i => i.Clone()));
            }
        }

        return inputs.ToDictionary(p => p.Key, p => (IReadOnlyList<PipeItem>)p.Value);
    }

    private sealed record NodeOutcome(PortItems Outputs, bool StopExecution, string? Error);
}
