namespace Mothership.Collector.Configuration;

public class KafkaOptions
{
    /// <summary>Kafka bootstrap servers, read from <c>ConnectionStrings:kafka</c>.</summary>
    public required string BootstrapServers { get; set; }
}
