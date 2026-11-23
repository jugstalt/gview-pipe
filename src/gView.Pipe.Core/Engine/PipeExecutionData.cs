using gView.Pipe.Abstraction.Data;
using gView.Pipe.Abstraction.Execution;
using gView.Pipe.Abstraction.Serialization;
using gView.Pipe.Abstraction.Workflows;
using gView.Pipe.Core.Options;
using System.Text.Json;

namespace gView.Pipe.Core.Engine;

/// <summary>
/// The item data an execution keeps (ADR 0045): per node run and port the first items up to a number and a size;
/// the counts stay complete, so a port with fewer items than its count is truncated.
/// </summary>
static public class PipeExecutionData
{
    /// <summary>The limits for a workflow: its own settings, else the instance's.</summary>
    static public (int MaxItems, long MaxBytes) Limits(PipeWorkflowSettings settings, PipeExecutionOptions options)
        => (Math.Max(0, settings.MaxSavedItems ?? options.MaxSavedItems),
            Math.Max(0, (long)(settings.MaxSavedMegabytes ?? options.MaxSavedMegabytes)) * 1024 * 1024);

    /// <summary>
    /// A copy of the execution with at most <paramref name="maxItems"/> items and <paramref name="maxBytes"/> bytes
    /// of JSON per port, or without any item data. The items are shared with the original, not copied.
    /// </summary>
    static public PipeExecution Limit(PipeExecution execution, int maxItems, long maxBytes, bool withData = true)
    {
        var copy = new PipeExecution
        {
            Id = execution.Id,
            WorkflowId = execution.WorkflowId,
            WorkflowName = execution.WorkflowName,
            Mode = execution.Mode,
            Environment = execution.Environment,
            Status = execution.Status,
            StartedAt = execution.StartedAt,
            FinishedAt = execution.FinishedAt,
            Error = execution.Error,
            ErrorNodeId = execution.ErrorNodeId,
            ParentExecutionId = execution.ParentExecutionId,
            ParentWorkflowId = execution.ParentWorkflowId,
            Depth = execution.Depth,
            StartedBy = execution.StartedBy,
            ReplayOfExecutionId = execution.ReplayOfExecutionId,
            DataSaved = execution.DataSaved && withData
        };

        foreach (var (nodeId, run) in execution.NodeRuns)
        {
            copy.NodeRuns[nodeId] = new PipeNodeRun
            {
                NodeId = run.NodeId,
                NodeName = run.NodeName,
                Status = run.Status,
                StartedAt = run.StartedAt,
                FinishedAt = run.FinishedAt,
                Attempts = run.Attempts,
                Error = run.Error,
                Pinned = run.Pinned,
                // counts and logs stay; logs are diagnostics, not item data
                Inputs = withData ? Limit(run.Inputs, maxItems, maxBytes) : null,
                InputCounts = new Dictionary<string, int>(run.InputCounts),
                Outputs = withData ? Limit(run.Outputs, maxItems, maxBytes) : null,
                OutputCounts = new Dictionary<string, int>(run.OutputCounts),
                Logs = run.Logs.ToList()
            };
        }
        return copy;
    }

    static private Dictionary<string, List<PipeItem>>? Limit(Dictionary<string, List<PipeItem>>? ports, int maxItems, long maxBytes)
        => ports?.ToDictionary(p => p.Key, p => Limit(p.Value, maxItems, maxBytes));

    static private List<PipeItem> Limit(List<PipeItem> items, int maxItems, long maxBytes)
    {
        var kept = new List<PipeItem>(Math.Min(items.Count, maxItems));
        long bytes = 0;
        foreach (var item in items)
        {
            if (kept.Count >= maxItems)
            {
                break;
            }
            // the size of the item's JSON; binary data lives in the binary store and is only referenced
            bytes += JsonSerializer.SerializeToUtf8Bytes(item.Json, PipeJson.Options).Length;
            if (bytes > maxBytes)
            {
                break;
            }
            kept.Add(item);
        }
        return kept.Count == items.Count ? items : kept;
    }
}
