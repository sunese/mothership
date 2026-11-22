namespace Mothership.BlobStore;

/// <summary>
/// Enforces retention by deleting blobs. Deliberately separate from <see cref="IBlobWriter"/>
/// so that deleting is a capability granted on its own. Granted only to the blob sweeper.
/// </summary>
public interface IBlobSweeper
{
    /// <summary>
    /// Deletes every blob that was last written before <paramref name="cutoff"/>, plus
    /// leftover temporary files from interrupted writes. Returns the number of blobs deleted.
    /// </summary>
    Task<int> DeleteWrittenBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default);
}
