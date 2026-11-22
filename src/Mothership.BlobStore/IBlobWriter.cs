namespace Mothership.BlobStore;

/// <summary>
/// Stores blobs. Granted to the collector only.
/// </summary>
public interface IBlobWriter
{
    /// <summary>
    /// Stores <paramref name="content"/> and returns its id. Writing content that is
    /// already stored is a no-op apart from refreshing its age, so retries are safe.
    /// </summary>
    /// <exception cref="ArgumentException">The content is larger than the configured maximum.</exception>
    Task<BlobId> WriteAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default);
}
