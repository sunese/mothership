using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Mothership.BlobSweeper;

/// <summary>Traces and metrics of the blob sweeper, under the source and meter name <see cref="Name"/>.</summary>
public sealed class SweeperTelemetry
{
    public const string Name = "Mothership.BlobSweeper";

    public static readonly ActivitySource ActivitySource = new(Name);

    private readonly Counter<long> blobsDeleted;
    private readonly Counter<long> sweepsFailed;

    public SweeperTelemetry(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(Name);
        blobsDeleted = meter.CreateCounter<long>(
            "mothership.blob_sweeper.blobs.deleted", "{blob}", "Blobs deleted after the retention period.");
        sweepsFailed = meter.CreateCounter<long>(
            "mothership.blob_sweeper.sweeps.failed", "{sweep}", "Sweeps that failed.");
    }

    public void BlobsDeleted(int count) => blobsDeleted.Add(count);

    public void SweepFailed() => sweepsFailed.Add(1);
}
