using Microsoft.Extensions.Options;

namespace Mothership.BlobStore.Tests;

/// <summary>A clock the test moves by hand.</summary>
internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>A fresh store root per test, deleted afterwards.</summary>
internal sealed class TempStore : IDisposable
{
    public TempStore(int maxBlobBytes = 1024 * 1024)
    {
        Root = Path.Combine(Path.GetTempPath(), "mothership-blobstore-tests", Guid.NewGuid().ToString("N"));
        Clock = new ManualTimeProvider(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));
        Store = new FileSystemBlobStore(
            Options.Create(new BlobStoreOptions { RootPath = Root, MaxBlobBytes = maxBlobBytes }),
            Clock);
    }

    public string Root { get; }
    public ManualTimeProvider Clock { get; }
    public FileSystemBlobStore Store { get; }

    public void Dispose()
    {
        if (Directory.Exists(Root))
            Directory.Delete(Root, recursive: true);
    }
}
