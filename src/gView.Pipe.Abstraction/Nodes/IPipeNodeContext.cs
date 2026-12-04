using gView.Pipe.Abstraction.Credentials;
using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Execution;
using gView.Pipe.Abstraction.Expressions;
using gView.Pipe.Abstraction.Variables;
using gView.Pipe.Abstraction.Workflows;
using Microsoft.Extensions.Logging;
using System.Text.Json.Nodes;

namespace gView.Pipe.Abstraction.Nodes;

public interface IPipeNodeContext
{
    string WorkflowId { get; }
    string WorkflowName { get; }
    string ExecutionId { get; }
    string NodeId { get; }
    string NodeName { get; }

    /// <summary>The environment of the execution.</summary>
    string Environment { get; }

    /// <summary>
    /// The variables of workflow, group and instance for <see cref="Environment"/>. Script nodes pass them to the
    /// process; mask <see cref="PipeResolvedVariables.SecretValues"/> in anything they output.
    /// </summary>
    PipeResolvedVariables Variables { get; }

    /// <summary>Ports that received data (connected input ports).</summary>
    IReadOnlyCollection<string> InputPorts { get; }

    IReadOnlyList<PipeItem> GetInput(string port = PipePorts.Main);

    /// <summary>The node's parameters as stored in the workflow, expressions not evaluated.</summary>
    JsonObject RawParameters { get; }

    /// <summary>
    /// Returns the parameters with all <c>{{ }}</c> expressions evaluated against <paramref name="item"/>.
    /// </summary>
    TParameters GetParameters<TParameters>(PipeItem? item = null, int itemIndex = 0)
        where TParameters : class, new();

    /// <summary>Evaluates a template string such as <c>"Hello {{ $json.name }}"</c>.</summary>
    JsonNode? Evaluate(string template, PipeItem? item = null, int itemIndex = 0);

    /// <summary>The variables expressions see for <paramref name="item"/>; pass it to <see cref="IPipeScriptRunner"/>.</summary>
    PipeExpressionScope CreateExpressionScope(PipeItem? item = null, int itemIndex = 0);

    Task<PipeCredential> GetCredentialAsync(string credentialId, CancellationToken cancellationToken = default);

    Task<TData> GetCredentialAsync<TData>(string credentialId, CancellationToken cancellationToken = default)
        where TData : class, new();

    IPipeBinaryStore BinaryStore { get; }

    /// <summary>
    /// Runs another workflow as a sub-workflow, starting at its <see cref="Triggers.IPipeSubWorkflowTrigger"/> node
    /// with <paramref name="items"/>, and returns its execution once it has finished (successful or not).
    /// The sub-workflow shares this execution's binary store.
    /// </summary>
    /// <exception cref="PipeException">The workflow doesn't exist, has no such trigger, is already running too often,
    /// or the nesting limit is reached.</exception>
    Task<PipeExecution> ExecuteWorkflowAsync(string workflowId, IReadOnlyList<PipeItem> items, CancellationToken cancellationToken = default);

    ILogger Logger { get; }

    /// <summary>Services of the current execution scope.</summary>
    IServiceProvider Services { get; }

    /// <summary>
    /// Tells how far the node is while it runs, e.g. after every thousand features; the editor shows it on the node.
    /// Call it as often as convenient: the engine passes on at most two reports a second (the latest wins). Nothing is
    /// stored; log what belongs into the history. The default does nothing, for contexts written before this member.
    /// </summary>
    void ReportProgress(PipeNodeProgress progress) { }

    /// <summary>
    /// The error setting of the node. The engine applies it when the node fails; a node in set mode applies it per
    /// record (ADR 0049). The default is <see cref="PipeNodeErrorMode.Stop"/>, for contexts written before this member.
    /// </summary>
    PipeNodeErrorMode ErrorMode => PipeNodeErrorMode.Stop;
}
