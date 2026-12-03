using gView.Pipe.Core.Options;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace gView.Pipe.Core.Engine;

/// <summary>
/// Deletes the temp folders that executions left behind when the process stopped during a run: at start and every
/// hour. A running execution holds the lock file of its folder, so folders in use are never touched (ADR 0047).
/// </summary>
internal sealed class PipeTempCleanup : BackgroundService
{
    static public readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private readonly PipeCoreOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<PipeTempCleanup> _logger;

    public PipeTempCleanup(IOptions<PipeCoreOptions> options, TimeProvider time, ILogger<PipeTempCleanup> logger)
    {
        _options = options.Value;
        _time = time;
        _logger = logger;
    }

    public int Sweep()
    {
        var root = PipeExecutionBinaryStore.RootOf(_options.TempPath);
        var deleted = PipeExecutionBinaryStore.Sweep(root, Interval, _time.GetUtcNow());
        if (deleted > 0)
        {
            _logger.LogInformation("{Count} temp folder(s) of ended executions deleted below {Root}", deleted, root);
        }
        return deleted;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, _time);
        do
        {
            try
            {
                Sweep();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Deleting the temp folders of ended executions failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
