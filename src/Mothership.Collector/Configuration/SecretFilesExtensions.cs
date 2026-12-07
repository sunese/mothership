using Microsoft.Extensions.Configuration;

namespace Mothership.Collector.Configuration;

public static class SecretFilesExtensions
{
    public const string DefaultDirectory = "/run/secrets";

    /// <summary>
    /// Adds the files in <paramref name="directory"/> as configuration, one file per key.
    /// Nothing is added if the directory does not exist. Fails with the file name if a file cannot be read.
    /// https://learn.microsoft.com/dotnet/core/extensions/configuration-providers#key-per-file-configuration-provider
    /// </summary>
    public static IConfigurationBuilder AddSecretFiles(this IConfigurationBuilder builder, string directory = DefaultDirectory)
    {
        if (!Directory.Exists(directory))
            return builder;

        foreach (var path in Directory.EnumerateFiles(directory))
        {
            try
            {
                using var stream = File.OpenRead(path);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException)
            {
                throw new InvalidOperationException(
                    $"Secret file '{path}' cannot be read by this user. Check the host file's owner and mode.", e);
            }
        }

        return builder.AddKeyPerFile(directory, optional: true);
    }
}
