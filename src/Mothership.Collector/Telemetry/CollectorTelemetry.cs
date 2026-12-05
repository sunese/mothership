using System.Diagnostics;
using System.Diagnostics.Metrics;
using Confluent.Kafka;

namespace Mothership.Collector.Telemetry;

/// <summary>Traces and metrics of the collector, under the source and meter name <see cref="Name"/>.</summary>
/// <remarks>
/// Messaging attributes follow the OpenTelemetry semantic conventions for Kafka:
/// https://opentelemetry.io/docs/specs/semconv/messaging/kafka/
/// </remarks>
public sealed class CollectorTelemetry
{
    public const string Name = "Mothership.Collector";

    public static readonly ActivitySource ActivitySource = new(Name);

    private readonly Counter<long> eventsPublished;

    public CollectorTelemetry(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(Name);
        eventsPublished = meter.CreateCounter<long>(
            "mothership.collector.events.published", "{event}", "Events appended to the mail event topic.");
    }

    public void EventPublished(string eventType) =>
        eventsPublished.Add(1, new KeyValuePair<string, object?>("mothership.event.type", eventType));

    /// <summary>Starts a producer span named <c>send {topic}</c>.</summary>
    public static Activity? StartSend(string topic, string key)
    {
        var activity = ActivitySource.StartActivity($"send {topic}", ActivityKind.Producer);
        activity?.SetTag("messaging.system", "kafka");
        activity?.SetTag("messaging.operation.type", "send");
        activity?.SetTag("messaging.operation.name", "send");
        activity?.SetTag("messaging.destination.name", topic);
        activity?.SetTag("messaging.kafka.message.key", key);
        return activity;
    }

    public static void SetDelivered(Activity? activity, TopicPartitionOffset delivered)
    {
        activity?.SetTag("messaging.destination.partition.id", delivered.Partition.Value.ToString());
        activity?.SetTag("messaging.kafka.offset", delivered.Offset.Value);
    }

    public static void SetFailed(Activity? activity, Exception exception)
    {
        activity?.AddException(exception);
        activity?.SetStatus(ActivityStatusCode.Error);
    }
}
