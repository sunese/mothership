using Microsoft.Extensions.Options;
using Mothership.Summarizer.Network;

namespace Mothership.Summarizer.Configuration;

public sealed class LlmOptionsValidator : IValidateOptions<LlmOptions>
{
    public ValidateOptionsResult Validate(string? name, LlmOptions options)
    {
        var errors = new List<string>();

        if (!Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var endpoint)
            || (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps))
        {
            errors.Add("Llm:Endpoint must be an absolute http or https URL.");
        }
        else if (!LocalNetwork.ResolvesToLocalAsync(endpoint.DnsSafeHost, CancellationToken.None).GetAwaiter().GetResult())
        {
            errors.Add($"Llm:Endpoint host {endpoint.DnsSafeHost} must resolve only to loopback or private network addresses.");
        }

        if (string.IsNullOrWhiteSpace(options.Model))
            errors.Add("Llm:Model is required.");
        if (string.IsNullOrWhiteSpace(options.DecisionModel))
            errors.Add("Llm:DecisionModel is required.");
        if (options.ContextTokens < 1_024)
            errors.Add("Llm:ContextTokens must be at least 1024.");
        if (options.MaxOutputTokens is < 16 or > 1_000)
            errors.Add("Llm:MaxOutputTokens must be between 16 and 1000.");
        if (options.TimeoutSeconds < 1)
            errors.Add("Llm:TimeoutSeconds must be at least 1.");
        if (options.MaxAttempts is < 1 or > 3)
            errors.Add("Llm:MaxAttempts must be between 1 and 3.");
        if (options.RetryDelaySeconds < 0)
            errors.Add("Llm:RetryDelaySeconds must not be negative.");

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
