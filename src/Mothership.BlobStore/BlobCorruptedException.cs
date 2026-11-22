namespace Mothership.BlobStore;

/// <summary>
/// A stored blob does not match its id or exceeds the size limit. The store never returns
/// such bytes; it fails closed instead.
/// </summary>
public class BlobCorruptedException(BlobId id, string reason)
    : Exception($"Blob {id} is corrupted: {reason}")
{
    public BlobId BlobId { get; } = id;
}
