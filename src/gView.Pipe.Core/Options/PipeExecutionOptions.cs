namespace gView.Pipe.Core.Options;

/// <summary>How much item data the execution history keeps (ADR 0045).</summary>
public sealed class PipeExecutionOptions
{
    /// <summary>Items saved per node run and port; the rest is only counted.</summary>
    public int MaxSavedItems { get; set; } = 1000;

    /// <summary>Megabytes of item JSON saved per node run and port.</summary>
    public int MaxSavedMegabytes { get; set; } = 20;
}
