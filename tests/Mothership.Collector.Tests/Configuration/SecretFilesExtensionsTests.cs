using Microsoft.Extensions.Configuration;
using Mothership.Collector.Configuration;

namespace Mothership.Collector.Tests.Configuration;

public sealed class SecretFilesExtensionsTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Secret_file_replaces_an_earlier_source()
    {
        File.WriteAllText(Path.Combine(_directory, "Imap__Password"), "from-file\n");

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Imap:Password"] = "from-env" })
            .AddSecretFiles(_directory)
            .Build();

        Assert.Equal("from-file", configuration["Imap:Password"]);
    }

    [Fact]
    public void Missing_directory_adds_nothing()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Imap:Password"] = "from-env" })
            .AddSecretFiles(Path.Combine(_directory, "missing"))
            .Build();

        Assert.Equal("from-env", configuration["Imap:Password"]);
    }

    [Fact]
    public void Unreadable_file_fails_with_its_path()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
            return;

        var path = Path.Combine(_directory, "Imap__Password");
        File.WriteAllText(path, "secret");
        File.SetUnixFileMode(path, UnixFileMode.None);

        var e = Assert.Throws<InvalidOperationException>(() => new ConfigurationBuilder().AddSecretFiles(_directory));

        Assert.Contains(path, e.Message);
    }
}
