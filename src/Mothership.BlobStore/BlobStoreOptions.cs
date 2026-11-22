namespace Mothership.BlobStore;

/// <summary>
/// Settings for the filesystem blob store, bound from the <c>BlobStore</c> section
/// (environment variables <c>BlobStore__RootPath</c> and <c>BlobStore__MaxBlobBytes</c>).
/// </summary>
public class BlobStoreOptions
{
    public const string SectionName = "BlobStore";

    /// <summary>Absolute path of the store's root directory. Required; there is no default.</summary>
    public string? RootPath { get; set; }

    /// <summary>
    /// Largest blob accepted on write and on read. The collector already caps sanitized
    /// bodies; this is the store's own backstop. Defaults to 1 MiB.
    /// </summary>
    public int MaxBlobBytes { get; set; } = 1024 * 1024;
}
