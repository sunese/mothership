using System.Text;

namespace Mothership.BlobStore.Tests;

public sealed class FileSystemBlobStoreTests : IDisposable
{
    private readonly TempStore _temp = new();
    private FileSystemBlobStore Store => _temp.Store;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Written_blob_reads_back_identically()
    {
        var content = Encoding.UTF8.GetBytes("Hej Sune, mødet er flyttet.");

        var id = await Store.WriteAsync(content, Ct);

        Assert.Equal(content, await Store.ReadAsync(id, Ct));
        Assert.Equal(BlobId.FromContent(content), id);
    }

    [Fact]
    public async Task Empty_blob_is_allowed()
    {
        var id = await Store.WriteAsync(Array.Empty<byte>(), Ct);

        Assert.Equal(Array.Empty<byte>(), await Store.ReadAsync(id, Ct));
    }

    [Fact]
    public async Task Blob_is_stored_under_fanned_out_hash_path()
    {
        var id = await Store.WriteAsync("abc"u8.ToArray(), Ct);

        var expected = Path.Combine(_temp.Root, "sha256", "ba", "78", id.Hex);
        Assert.True(File.Exists(expected));
    }

    [Fact]
    public async Task Writing_the_same_content_twice_is_idempotent()
    {
        var first = await Store.WriteAsync("same"u8.ToArray(), Ct);
        var second = await Store.WriteAsync("same"u8.ToArray(), Ct);

        Assert.Equal(first, second);
        Assert.Single(Directory.EnumerateFiles(Path.Combine(_temp.Root, "sha256"), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task No_temp_files_are_left_after_writes()
    {
        await Store.WriteAsync("one"u8.ToArray(), Ct);
        await Store.WriteAsync("one"u8.ToArray(), Ct);

        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_temp.Root, "tmp")));
    }

    [Fact]
    public async Task Concurrent_writes_of_the_same_content_all_succeed()
    {
        var content = Encoding.UTF8.GetBytes(new string('x', 64 * 1024));

        var ids = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Store.WriteAsync(content, Ct)));

        Assert.All(ids, id => Assert.Equal(ids[0], id));
        Assert.Equal(content, await Store.ReadAsync(ids[0], Ct));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_temp.Root, "tmp")));
    }

    [Fact]
    public async Task Reading_a_missing_blob_returns_null()
    {
        Assert.Null(await Store.ReadAsync(BlobId.FromContent("never written"u8), Ct));
    }

    [Fact]
    public async Task Reading_a_tampered_blob_fails_closed()
    {
        var id = await Store.WriteAsync("original"u8.ToArray(), Ct);
        await File.WriteAllTextAsync(Store.PathFor(id), "tampered", Ct);

        var error = await Assert.ThrowsAsync<BlobCorruptedException>(() => Store.ReadAsync(id, Ct));
        Assert.Equal(id, error.BlobId);
    }

    [Fact]
    public async Task Writing_more_than_the_maximum_is_rejected()
    {
        using var small = new TempStore(maxBlobBytes: 4);

        await Assert.ThrowsAsync<ArgumentException>(() => small.Store.WriteAsync("12345"u8.ToArray(), Ct));
        Assert.Null(await small.Store.ReadAsync(BlobId.FromContent("12345"u8), Ct));
    }

    [Fact]
    public async Task Reading_a_blob_larger_than_the_maximum_fails_closed()
    {
        var id = await Store.WriteAsync("12345"u8.ToArray(), Ct);
        using var smaller = new TempStoreSharingRoot(_temp.Root, maxBlobBytes: 4);

        await Assert.ThrowsAsync<BlobCorruptedException>(() => smaller.Store.ReadAsync(id, Ct));
    }

    [Fact]
    public async Task Sweep_deletes_blobs_written_before_the_cutoff_only()
    {
        var old = await Store.WriteAsync("old"u8.ToArray(), Ct);
        _temp.Clock.Now += TimeSpan.FromDays(10);
        var recent = await Store.WriteAsync("recent"u8.ToArray(), Ct);

        var deleted = await Store.DeleteWrittenBeforeAsync(_temp.Clock.Now - TimeSpan.FromDays(5), Ct);

        Assert.Equal(1, deleted);
        Assert.Null(await Store.ReadAsync(old, Ct));
        Assert.NotNull(await Store.ReadAsync(recent, Ct));
    }

    [Fact]
    public async Task Rewriting_existing_content_refreshes_its_age()
    {
        var id = await Store.WriteAsync("shared by two mails"u8.ToArray(), Ct);
        _temp.Clock.Now += TimeSpan.FromDays(10);
        await Store.WriteAsync("shared by two mails"u8.ToArray(), Ct);

        var deleted = await Store.DeleteWrittenBeforeAsync(_temp.Clock.Now - TimeSpan.FromDays(5), Ct);

        Assert.Equal(0, deleted);
        Assert.NotNull(await Store.ReadAsync(id, Ct));
    }

    [Fact]
    public async Task Sweep_removes_stale_temp_files_and_ignores_foreign_files()
    {
        await Store.WriteAsync("anything"u8.ToArray(), Ct);
        var staleTemp = Path.Combine(_temp.Root, "tmp", "interrupted");
        var foreign = Path.Combine(_temp.Root, "sha256", "README");
        await File.WriteAllTextAsync(staleTemp, "half", Ct);
        await File.WriteAllTextAsync(foreign, "not a blob", Ct);
        File.SetLastWriteTimeUtc(staleTemp, DateTime.UnixEpoch);
        File.SetLastWriteTimeUtc(foreign, DateTime.UnixEpoch);

        await Store.DeleteWrittenBeforeAsync(_temp.Clock.Now - TimeSpan.FromDays(1), Ct);

        Assert.False(File.Exists(staleTemp));
        Assert.True(File.Exists(foreign));
    }

    [Fact]
    public async Task Sweep_on_an_empty_store_does_nothing()
    {
        Assert.Equal(0, await Store.DeleteWrittenBeforeAsync(_temp.Clock.Now, Ct));
    }

    [Fact]
    public async Task Files_and_directories_are_private_to_the_owner_on_unix()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix permissions only.");
            return;
        }

        var id = await Store.WriteAsync("secret"u8.ToArray(), Ct);
        var path = Store.PathFor(id);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
            File.GetUnixFileMode(Path.GetDirectoryName(path)!));
    }

    /// <summary>A second store over an existing root, with different settings.</summary>
    private sealed class TempStoreSharingRoot(string root, int maxBlobBytes) : IDisposable
    {
        public FileSystemBlobStore Store { get; } = new(
            Microsoft.Extensions.Options.Options.Create(new BlobStoreOptions { RootPath = root, MaxBlobBytes = maxBlobBytes }),
            TimeProvider.System);

        public void Dispose() { }
    }
}
