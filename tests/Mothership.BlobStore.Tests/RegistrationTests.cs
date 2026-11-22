using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Mothership.BlobStore.Tests;

public class RegistrationTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => KeyValuePair.Create(v.Key, v.Value)))
            .Build();

    private static readonly IConfiguration ValidConfig =
        Config(("BlobStore:RootPath", Path.Combine(Path.GetTempPath(), "mothership-blobstore-registration")));

    [Fact]
    public void Reader_registration_grants_only_reading()
    {
        using var provider = new ServiceCollection().AddBlobReader(ValidConfig).BuildServiceProvider();

        Assert.NotNull(provider.GetService<IBlobReader>());
        Assert.Null(provider.GetService<IBlobWriter>());
        Assert.Null(provider.GetService<IBlobSweeper>());
    }

    [Fact]
    public void Writer_registration_grants_only_writing()
    {
        using var provider = new ServiceCollection().AddBlobWriter(ValidConfig).BuildServiceProvider();

        Assert.NotNull(provider.GetService<IBlobWriter>());
        Assert.Null(provider.GetService<IBlobReader>());
        Assert.Null(provider.GetService<IBlobSweeper>());
    }

    [Fact]
    public void Sweeper_registration_grants_only_sweeping()
    {
        using var provider = new ServiceCollection().AddBlobSweeper(ValidConfig).BuildServiceProvider();

        Assert.NotNull(provider.GetService<IBlobSweeper>());
        Assert.Null(provider.GetService<IBlobReader>());
        Assert.Null(provider.GetService<IBlobWriter>());
    }

    [Theory]
    [InlineData(null, "BlobStore__RootPath is required.")]
    [InlineData("relative/blobs", "BlobStore__RootPath must be an absolute path.")]
    public void Invalid_root_path_fails_validation(string? rootPath, string expected)
    {
        using var provider = new ServiceCollection()
            .AddBlobReader(Config(("BlobStore:RootPath", rootPath)))
            .BuildServiceProvider();

        var error = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<BlobStoreOptions>>().Value);
        Assert.Contains(expected, error.Failures);
    }

    [Fact]
    public void Non_positive_maximum_fails_validation()
    {
        var result = new BlobStoreOptionsValidator().Validate(null, new BlobStoreOptions { RootPath = "/blobs", MaxBlobBytes = 0 });

        Assert.True(result.Failed);
    }
}
