using gView.Pipe.Abstraction.Data;
using Microsoft.Extensions.Logging;

namespace gView.Pipe.Abstraction.Execution;

/// <summary>One run of a workflow.</summary>
public sealed class PipeExecution
{
    public string Id { get; set; } = "";
    public string WorkflowId { get; set; } = "";
    public string WorkflowName { get; set; } = "";
    public PipeExecutionMode Mode { get; set; }

    /// <summary>The environment the variables were resolved for.</summary>
    public string Environment { get; set; } = gView.Pipe.Abstraction.Variables.PipeEnvironments.Default;
    public PipeExecutionStatus Status { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string? Error { get; set; }
    public string? ErrorNodeId { get; set; }

    /// <summary>Execution that started this one: the caller of a sub-workflow, or the failed run of an error workflow.</summary>
    public string? ParentExecutionId { get; set; }

    public string? ParentWorkflowId { get; set; }

    /// <summary>Nesting level of sub-workflow calls; 0 for top-level executions.</summary>
    public int Depth { get; set; }

    /// <summary>Who started it when known, e.g. <c>api:CI Deploy</c> for an API key.</summary>
    public string? StartedBy { get; set; }

    /// <summary>The execution this one replays (mode <see cref="PipeExecutionMode.Replay"/>).</summary>
    public string? ReplayOfExecutionId { get; set; }

    /// <summary>False when the workflow is configured not to store item data.</summary>
    public bool DataSaved { get; set; } = true;

    /// <summary>Runs per node id.</summary>
    public Dictionary<string, PipeNodeRun> NodeRuns { get; set; } = new();
}

public sealed class PipeNodeRun
{
    public string NodeId { get; set; } = "";
    public string NodeName { get; set; } = "";
    public PipeNodeRunStatus Status { get; set; } = PipeNodeRunStatus.Waiting;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public int Attempts { get; set; }
    public string? Error { get; set; }

    /// <summary>The node was not executed; its outputs are the workflow's pin data.</summary>
    public bool Pinned { get; set; }

    /// <summary>Input items per port, as the node received them (null when data is not saved).</summary>
    public Dictionary<string, List<PipeItem>>? Inputs { get; set; }

    public Dictionary<string, int> InputCounts { get; set; } = new();

    /// <summary>Output items per port (null when data is not saved).</summary>
    public Dictionary<string, List<PipeItem>>? Outputs { get; set; }

    public Dictionary<string, int> OutputCounts { get; set; } = new();

    /// <summary>What the node logged during this run, plus the engine's messages about it (retries, errors).</summary>
    public List<PipeLogEntry> Logs { get; set; } = new();

    /// <summary>How far the node is while it runs (ADR 0048); null when it reports nothing or has finished. Not stored.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Nodes.PipeNodeProgress? Progress { get; set; }

    /// <summary>The saved items of the output port are only the first ones of <see cref="OutputCounts"/> (ADR 0045).</summary>
    public bool IsOutputTruncated(string port)
        => Outputs?.GetValueOrDefault(port) is { } items && items.Count < OutputCounts.GetValueOrDefault(port);

    /// <summary>The saved items of the input port are only the first ones of <see cref="InputCounts"/> (ADR 0045).</summary>
    public bool IsInputTruncated(string port)
        => Inputs?.GetValueOrDefault(port) is { } items && items.Count < InputCounts.GetValueOrDefault(port);

    /// <summary>Any port of the run saved fewer items than it had.</summary>
    public bool HasTruncatedData()
        => (Outputs?.Keys.Any(IsOutputTruncated) ?? false) || (Inputs?.Keys.Any(IsInputTruncated) ?? false);
}

public sealed record PipeLogEntry(DateTimeOffset Timestamp, LogLevel Level, string Message);

public enum PipeExecutionMode
{
    Manual,
    Trigger,

    /// <summary>Called by an Execute Workflow node of another execution.</summary>
    SubWorkflow,

    /// <summary>Error workflow, started because another execution failed.</summary>
    Error,

    /// <summary>Runs a stored execution again with the current workflow; behaves like <see cref="Trigger"/>.</summary>
    Replay,

    /// <summary>Started through the REST API (ADR 0020); behaves like <see cref="Trigger"/>.</summary>
    Api
}

public enum PipeExecutionStatus
{
    Running,
    Success,
    Error,
    Canceled,

    /// <summary>Waits for a free slot of the workflow; only seen in live views, never stored.</summary>
    Queued
}

public enum PipeNodeRunStatus
{
    Waiting,
    Running,
    Success,
    Error,
    Skipped,
    Disabled,
    Canceled
}
