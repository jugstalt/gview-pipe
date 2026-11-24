namespace gView.Pipe.Core.Options;

/// <summary>Sandbox limits for JavaScript in expressions and Code nodes.</summary>
public class PipeScriptOptions
{
    public TimeSpan ExpressionTimeout { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Statement limit for a single expression; 0 = unlimited.</summary>
    public int ExpressionMaxStatements { get; set; } = 100_000;

    /// <summary>Time a script such as the Code node may run; long enough for all items of a large run at once (ADR 0046).</summary>
    public TimeSpan CodeTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Memory limit of a single expression; 0 = unlimited.</summary>
    public long MemoryLimitBytes { get; set; } = 64 * 1024 * 1024;

    /// <summary>
    /// Memory limit of scripts such as the Code node; 0 = unlimited, the default (ADR 0046). Jint counts the bytes a script
    /// allocates, not those it holds: all items of a large run at once easily allocate gigabytes.
    /// </summary>
    public long CodeMemoryLimitBytes { get; set; }

    /// <summary>A node run that evaluates more expressions in JavaScript than this writes a warning to its log; 0 = never.</summary>
    public int ManyEvaluationsWarning { get; set; } = 10_000;

    public int MaxRecursionDepth { get; set; } = 256;
}
