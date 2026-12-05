using Microsoft.Extensions.Options;

namespace Mothership.Collector.Configuration;

public class KafkaOptionsValidator : IValidateOptions<KafkaOptions>
{
    public ValidateOptionsResult Validate(string? name, KafkaOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.BootstrapServers))
        {
            return ValidateOptionsResult.Fail("ConnectionStrings:kafka is required.");
        }

        return ValidateOptionsResult.Success;
    }
}
