namespace Mothership.BlobStore;

/// <summary>
/// Reads blobs. Granted to the summarizer only.
/// </summary>
public interface IBlobReader
{
    /// <summary>
    /// Returns the blob's bytes, or <c>null</c> if it does not exist (never written, or
    /// already removed by retention). Callers must treat <c>null</c> as a failure to record,
    /// not something to work around.
    /// </summary>
    /// <exception cref="BlobCorruptedException">The stored bytes do not match the id, or are too large.</exception>
    Task<byte[]?> ReadAsync(BlobId id, CancellationToken cancellationToken = default);
}
