using Microsoft.Extensions.Options;

namespace Mothership.BlobStore;

/// <summary>
/// Fails startup on a missing or relative root path. A relative path would depend on the
/// working directory, which differs between dev, Compose and tests.
/// </summary>
public class BlobStoreOptionsValidator : IValidateOptions<BlobStoreOptions>
{
    public ValidateOptionsResult Validate(string? name, BlobStoreOptions options)
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.RootPath))
            failures.Add("BlobStore__RootPath is required.");
        else if (!Path.IsPathFullyQualified(options.RootPath))
            failures.Add("BlobStore__RootPath must be an absolute path.");

        if (options.MaxBlobBytes < 1)
            failures.Add("BlobStore__MaxBlobBytes must be at least 1.");

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
