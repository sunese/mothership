using System.Diagnostics;
using System.Text;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;
using Mothership.Collector.Telemetry;
using Mothership.Contracts;
using Mothership.Contracts.Events;

namespace Mothership.Collector.Events;

/// <summary>Appends events to <see cref="Topics.MailEvents"/>.</summary>
/// <remarks>Confluent.Kafka 2.16.0: https://docs.confluent.io/kafka-clients/dotnet/current/overview.html</remarks>
public sealed class EventPublisher(
    IProducer<string, string> producer,
    CollectorTelemetry telemetry,
    ILogger<EventPublisher> logger) : IEventPublisher
{
    public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken) where TEvent : IMailEvent
    {
        using var activity = CollectorTelemetry.StartSend(Topics.MailEvents, @event.MailId);
        activity?.SetTag("mothership.event.type", TEvent.EventType);
        activity?.SetTag("mothership.event.id", @event.EventId);

        var headers = new Headers
        {
            { EventHeaders.EventType, Encoding.UTF8.GetBytes(TEvent.EventType) },
            { EventHeaders.EventId, Encoding.UTF8.GetBytes(@event.EventId) },
        };
        // W3C trace context (traceparent, tracestate), so a consumer can link its span to this one.
        DistributedContextPropagator.Current.Inject(activity, headers,
            static (carrier, name, value) => ((Headers)carrier!).Add(name, Encoding.UTF8.GetBytes(value)));

        var message = new Message<string, string>
        {
            Key = @event.MailId,
            Value = EventJson.Serialize(@event),
            Headers = headers,
        };

        try
        {
            var result = await producer.ProduceAsync(Topics.MailEvents, message, cancellationToken);
            CollectorTelemetry.SetDelivered(activity, result.TopicPartitionOffset);
            telemetry.EventPublished(TEvent.EventType);
            logger.LogInformation("Appended {EventId} at {TopicPartitionOffset}.", @event.EventId, result.TopicPartitionOffset);
        }
        catch (Exception e)
        {
            CollectorTelemetry.SetFailed(activity, e);
            throw;
        }
    }
}
