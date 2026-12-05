using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Mothership.Summarizer.Configuration;

/// <summary>Telemetry settings, bound from the <c>Telemetry</c> section.</summary>
public sealed class TelemetryOptions
{
    /// <summary>
    /// Records the system prompt, the mail text sent to the models and their raw answers on the
    /// model spans. Development only: mail text in telemetry is a deliberate exception to
    /// "never log email bodies", allowed only with fixture mail.
    /// </summary>
    public bool CaptureModelContent { get; set; }
}

/// <summary>Rejects <see cref="TelemetryOptions.CaptureModelContent"/> outside Development.</summary>
public sealed class TelemetryOptionsValidator(IHostEnvironment environment) : IValidateOptions<TelemetryOptions>
{
    public ValidateOptionsResult Validate(string? name, TelemetryOptions options) =>
        options.CaptureModelContent && !environment.IsDevelopment()
            ? ValidateOptionsResult.Fail($"Telemetry:CaptureModelContent is only allowed in Development, not in {environment.EnvironmentName}.")
            : ValidateOptionsResult.Success;
}
