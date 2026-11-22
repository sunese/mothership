using System.Text;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;
using Mothership.Contracts;

namespace Mothership.Collector;

/// <summary>Appends events to <see cref="Topics.MailEvents"/>.</summary>
/// <remarks>Confluent.Kafka 2.16.0: https://docs.confluent.io/kafka-clients/dotnet/current/overview.html</remarks>
public sealed class EventPublisher(IProducer<string, string> producer, ILogger<EventPublisher> logger) : IEventPublisher
{
    public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken) where TEvent : IMailEvent
    {
        var message = new Message<string, string>
        {
            Key = @event.MailId,
            Value = EventJson.Serialize(@event),
            Headers = new Headers
            {
                { EventHeaders.EventType, Encoding.UTF8.GetBytes(TEvent.EventType) },
                { EventHeaders.EventId, Encoding.UTF8.GetBytes(@event.EventId) },
            },
        };

        var result = await producer.ProduceAsync(Topics.MailEvents, message, cancellationToken);
        logger.LogInformation("Appended {EventId} at {TopicPartitionOffset}.", @event.EventId, result.TopicPartitionOffset);
    }
}
