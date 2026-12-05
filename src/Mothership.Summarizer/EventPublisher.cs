using System.Text;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;
using Mothership.Contracts;

namespace Mothership.Summarizer;

public interface IEventPublisher
{
    /// <summary>Appends the event to <see cref="Topics.MailEvents"/>. Throws if the broker does not acknowledge it.</summary>
    Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken) where TEvent : IMailEvent;

    /// <summary>Copies a record that could not be handled to <see cref="Topics.MailEventsDeadLetter"/>, with its source and the error type in headers.</summary>
    Task DeadLetterAsync(ConsumeResult<string, string> source, Exception error, CancellationToken cancellationToken);
}

/// <remarks>Confluent.Kafka 2.16.0: https://docs.confluent.io/kafka-clients/dotnet/current/overview.html</remarks>
public sealed class EventPublisher(IProducer<string, string> producer, ILogger<EventPublisher> logger) : IEventPublisher
{
    public const string SourceTopicHeader = "source-topic";
    public const string SourcePartitionHeader = "source-partition";
    public const string SourceOffsetHeader = "source-offset";
    public const string ErrorTypeHeader = "error-type";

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

    public async Task DeadLetterAsync(ConsumeResult<string, string> source, Exception error, CancellationToken cancellationToken)
    {
        var headers = new Headers();
        foreach (var header in source.Message.Headers ?? [])
            headers.Add(header.Key, header.GetValueBytes());
        headers.Add(SourceTopicHeader, Encoding.UTF8.GetBytes(source.Topic));
        headers.Add(SourcePartitionHeader, Encoding.UTF8.GetBytes(source.Partition.Value.ToString()));
        headers.Add(SourceOffsetHeader, Encoding.UTF8.GetBytes(source.Offset.Value.ToString()));
        // The type only: an exception message may quote event content.
        headers.Add(ErrorTypeHeader, Encoding.UTF8.GetBytes(error.GetType().Name));

        var message = new Message<string, string> { Key = source.Message.Key, Value = source.Message.Value, Headers = headers };
        await producer.ProduceAsync(Topics.MailEventsDeadLetter, message, cancellationToken);
        logger.LogError("Dead-lettered {TopicPartitionOffset} after {ErrorType}.", source.TopicPartitionOffset, error.GetType().Name);
    }
}
