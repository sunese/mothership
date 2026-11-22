using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mothership.BlobStore;

namespace Mothership.BlobSweeper;

/// <summary>
/// Deletes blobs older than the retention period: once at startup, then once per sweep interval.
/// </summary>
public class SweeperBackgroundService(
    IBlobSweeper sweeper,
    IOptions<RetentionOptions> options,
    TimeProvider timeProvider,
    ILogger<SweeperBackgroundService> logger) : BackgroundService
{
    private readonly RetentionOptions retention = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(retention.SweepIntervalHours), timeProvider);
        do
        {
            await SweepOnceAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>
    /// Runs one sweep. A failure is logged and the next sweep runs as scheduled, so a
    /// transient filesystem error does not stop retention for good.
    /// </summary>
    internal async Task SweepOnceAsync(CancellationToken ct)
    {
        var cutoff = timeProvider.GetUtcNow().AddDays(-retention.Days);
        try
        {
            var deleted = await sweeper.DeleteWrittenBeforeAsync(cutoff, ct);
            logger.LogInformation("Deleted {Deleted} blobs last written before {Cutoff:O}.", deleted, cutoff);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Sweep for blobs last written before {Cutoff:O} failed.", cutoff);
        }
    }
}
