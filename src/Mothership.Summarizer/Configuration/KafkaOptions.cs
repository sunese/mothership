using Microsoft.Extensions.Options;

namespace Mothership.Summarizer.Configuration;

public sealed class KafkaOptions
{
    /// <summary>Kafka bootstrap servers, read from <c>ConnectionStrings:kafka</c>.</summary>
    public string BootstrapServers { get; set; } = string.Empty;
}

public sealed class KafkaOptionsValidator : IValidateOptions<KafkaOptions>
{
    public ValidateOptionsResult Validate(string? name, KafkaOptions options) =>
        string.IsNullOrWhiteSpace(options.BootstrapServers)
            ? ValidateOptionsResult.Fail("ConnectionStrings:kafka is required.")
            : ValidateOptionsResult.Success;
}
