using Microsoft.Extensions.Options;

namespace Mothership.BlobStore;

/// <summary>
/// Content-addressed blob store on a local directory.
/// </summary>
/// <remarks>
/// Layout under <see cref="BlobStoreOptions.RootPath"/>:
/// <list type="bullet">
/// <item><c>sha256/ab/cd/abcd…</c>: one immutable file per blob, fanned out by the first two
/// byte pairs of the hash so no directory grows huge.</item>
/// <item><c>tmp/</c>: writes in progress. A blob is written here, flushed to disk and then
/// renamed into place, so a reader never sees a half-written file.</item>
/// </list>
/// A blob's last-write time is its age for retention. Writing content that already exists
/// refreshes it, so a blob shared by several mails lives as long as the newest one.
/// Directories are created 0700 and files 0600 on Unix, because bodies are sensitive.
/// The writer and the reader must therefore run as the same user.
/// </remarks>
public sealed class FileSystemBlobStore : IBlobWriter, IBlobReader, IBlobSweeper
{
    private const string BlobDirectoryName = "sha256";
    private const string TempDirectoryName = "tmp";
    private const int MaxWriteAttempts = 3;

    private const UnixFileMode DirectoryMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private const UnixFileMode FileMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private readonly string _blobRoot;
    private readonly string _tempRoot;
    private readonly int _maxBlobBytes;
    private readonly TimeProvider _timeProvider;

    public FileSystemBlobStore(IOptions<BlobStoreOptions> options, TimeProvider timeProvider)
    {
        var rootPath = options.Value.RootPath
            ?? throw new InvalidOperationException("BlobStore__RootPath is required.");

        _blobRoot = Path.Combine(rootPath, BlobDirectoryName);
        _tempRoot = Path.Combine(rootPath, TempDirectoryName);
        _maxBlobBytes = options.Value.MaxBlobBytes;
        _timeProvider = timeProvider;
    }

    public async Task<BlobId> WriteAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default)
    {
        if (content.Length > _maxBlobBytes)
            throw new ArgumentException($"Blob is {content.Length} bytes; the maximum is {_maxBlobBytes}.", nameof(content));

        var id = BlobId.FromContent(content.Span);
        var path = PathFor(id);

        // The sweeper can delete an existing blob between our check and our touch, and
        // another writer can win the rename. Each attempt resolves one of those races,
        // so a small bound is enough.
        for (var attempt = 0; attempt < MaxWriteAttempts; attempt++)
        {
            if (TryRefreshAge(path))
                return id;

            if (await TryWriteNewAsync(path, content, cancellationToken))
                return id;
        }

        throw new IOException($"Could not store blob {id} after {MaxWriteAttempts} attempts.");
    }

    public async Task<byte[]?> ReadAsync(BlobId id, CancellationToken cancellationToken = default)
    {
        byte[] content;
        try
        {
            await using var stream = new FileStream(PathFor(id), new FileStreamOptions
            {
                Mode = System.IO.FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.Read,
                Options = FileOptions.Asynchronous,
            });

            if (stream.Length > _maxBlobBytes)
                throw new BlobCorruptedException(id, $"it is {stream.Length} bytes; the maximum is {_maxBlobBytes}.");

            content = new byte[stream.Length];
            await stream.ReadExactlyAsync(content, cancellationToken);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        if (BlobId.FromContent(content) != id)
            throw new BlobCorruptedException(id, "its content does not match its hash.");

        return content;
    }

    public Task<int> DeleteWrittenBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default)
    {
        var cutoffUtc = cutoff.UtcDateTime;

        // Leftovers from interrupted writes. Never referenced by any event.
        foreach (var file in EnumerateFiles(_tempRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.LastWriteTimeUtc < cutoffUtc)
                DeleteIfPresent(file);
        }

        var deleted = 0;
        foreach (var file in EnumerateFiles(_blobRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Only touch files that look like blobs. Anything else is not ours to delete.
            if (!BlobId.TryParse("sha256:" + file.Name, out _))
                continue;

            if (file.LastWriteTimeUtc < cutoffUtc && DeleteIfPresent(file))
                deleted++;
        }

        return Task.FromResult(deleted);
    }

    internal string PathFor(BlobId id) =>
        Path.Combine(_blobRoot, id.Hex[..2], id.Hex[2..4], id.Hex);

    private bool TryRefreshAge(string path)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, _timeProvider.GetUtcNow().UtcDateTime);
            return true;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Writes to a temp file and renames it into place. Returns false if another writer
    /// put the same blob in place first, in which case the caller refreshes its age instead.
    /// </summary>
    private async Task<bool> TryWriteNewAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        CreateDirectory(_tempRoot);
        CreateDirectory(Path.GetDirectoryName(path)!);

        var tempPath = Path.Combine(_tempRoot, Guid.NewGuid().ToString("N"));
        try
        {
            await using (var stream = new FileStream(tempPath, CreateOptions()))
            {
                await stream.WriteAsync(content, cancellationToken);
                // Durable before it becomes visible: a crash must not leave a renamed but empty blob.
                stream.Flush(flushToDisk: true);
            }

            File.SetLastWriteTimeUtc(tempPath, _timeProvider.GetUtcNow().UtcDateTime);

            try
            {
                File.Move(tempPath, path, overwrite: false);
                return true;
            }
            catch (IOException) when (File.Exists(path))
            {
                return false;
            }
        }
        finally
        {
            DeleteIfPresent(new FileInfo(tempPath));
        }
    }

    private static FileStreamOptions CreateOptions()
    {
        var options = new FileStreamOptions
        {
            Mode = System.IO.FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous,
        };

        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = FileMode;

        return options;
    }

    private static void CreateDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(path);
        else
            Directory.CreateDirectory(path, DirectoryMode);
    }

    private static IEnumerable<FileInfo> EnumerateFiles(string root) =>
        Directory.Exists(root)
            ? new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories)
            : [];

    private static bool DeleteIfPresent(FileInfo file)
    {
        try
        {
            if (!file.Exists)
                return false;
            file.Delete();
            return true;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }
}
