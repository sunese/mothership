using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Mothership.BlobStore;

/// <summary>
/// Registers one blob store capability at a time. An app calls only the method for the
/// capability it is granted, so the others are not even resolvable in its container.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>For the collector.</summary>
    public static IServiceCollection AddBlobWriter(this IServiceCollection services, IConfiguration configuration) =>
        services.AddFileSystemBlobStore(configuration)
            .AddSingleton<IBlobWriter>(sp => sp.GetRequiredService<FileSystemBlobStore>());

    /// <summary>For the summarizer.</summary>
    public static IServiceCollection AddBlobReader(this IServiceCollection services, IConfiguration configuration) =>
        services.AddFileSystemBlobStore(configuration)
            .AddSingleton<IBlobReader>(sp => sp.GetRequiredService<FileSystemBlobStore>());

    /// <summary>For the blob sweeper, the app that deletes expired blobs.</summary>
    public static IServiceCollection AddBlobSweeper(this IServiceCollection services, IConfiguration configuration) =>
        services.AddFileSystemBlobStore(configuration)
            .AddSingleton<IBlobSweeper>(sp => sp.GetRequiredService<FileSystemBlobStore>());

    private static IServiceCollection AddFileSystemBlobStore(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<BlobStoreOptions>()
            .Bind(configuration.GetSection(BlobStoreOptions.SectionName))
            .ValidateOnStart();

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<BlobStoreOptions>, BlobStoreOptionsValidator>());
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<FileSystemBlobStore>();
        return services;
    }
}
