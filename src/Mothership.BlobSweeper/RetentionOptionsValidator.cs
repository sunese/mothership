using Microsoft.Extensions.Options;

namespace Mothership.BlobSweeper;

/// <summary>Fails startup on a retention period or sweep interval below one unit.</summary>
public class RetentionOptionsValidator : IValidateOptions<RetentionOptions>
{
    public ValidateOptionsResult Validate(string? name, RetentionOptions options)
    {
        var failures = new List<string>();

        if (options.Days < 1)
            failures.Add("Retention__Days must be at least 1.");
        if (options.SweepIntervalHours < 1)
            failures.Add("Retention__SweepIntervalHours must be at least 1.");

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
