namespace Mothership.Collector.Checkpoints;

public interface ICheckpointStore
{
    /// <summary>Returns the latest checkpoint for the configured account, or null if there is none.</summary>
    Task<CollectorCheckpoint?> LoadAsync(CancellationToken cancellationToken);

    Task SaveAsync(CollectorCheckpoint checkpoint, CancellationToken cancellationToken);
}
