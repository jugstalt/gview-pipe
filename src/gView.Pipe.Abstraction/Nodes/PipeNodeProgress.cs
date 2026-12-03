namespace gView.Pipe.Abstraction.Nodes;

/// <summary>
/// How far a running node is, e.g. <c>new(1_200_000, 3_400_000, "1.2 M of 3.4 M features dissolved")</c>. The editor
/// shows it on the node: a bar with the share when <see cref="Total"/> is known, else a running bar, and the text.
/// </summary>
/// <param name="Done">Units done so far, e.g. features.</param>
/// <param name="Total">All units when known; null shows a bar without end.</param>
/// <param name="Text">One short line, e.g. what the node does just now; null shows the numbers.</param>
public sealed record PipeNodeProgress(long Done, long? Total = null, string? Text = null)
{
    /// <summary>Between 0 and 1, or null without a total.</summary>
    public double? Fraction => Total is > 0 and var total ? Math.Clamp((double)Done / total, 0, 1) : null;
}
