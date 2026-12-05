using System.Diagnostics;
using System.Text;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;
using Mothership.Contracts;
using Mothership.Contracts.Events;
using Mothership.Summarizer.Telemetry;

namespace Mothership.Summarizer.Events;

public interface IEventPublisher
{
    /// <summary>Appends the event to <see cref="Topics.MailEvents"/>. Throws if the broker does not acknowledge it.</summary>
    Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken) where TEvent : IMailEvent;

    /// <summary>Copies a record that could not be handled to <see cref="Topics.MailEventsDeadLetter"/>, with its source and the error type in headers.</summary>
    Task DeadLetterAsync(ConsumeResult<string, string> source, Exception error, CancellationToken cancellationToken);
}

/// <remarks>Confluent.Kafka 2.16.0: https://docs.confluent.io/kafka-clients/dotnet/current/overview.html</remarks>
public sealed class EventPublisher(
    IProducer<string, string> producer,
    SummarizerTelemetry telemetry,
    ILogger<EventPublisher> logger) : IEventPublisher
{
    public const string SourceTopicHeader = "source-topic";
    public const string SourcePartitionHeader = "source-partition";
    public const string SourceOffsetHeader = "source-offset";
    public const string ErrorTypeHeader = "error-type";

    public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken) where TEvent : IMailEvent
    {
        using var activity = SummarizerTelemetry.StartSend(Topics.MailEvents, @event.MailId);
        activity?.SetTag("mothership.event.type", TEvent.EventType);
        activity?.SetTag("mothership.event.id", @event.EventId);

        var headers = new Headers
        {
            { EventHeaders.EventType, Encoding.UTF8.GetBytes(TEvent.EventType) },
            { EventHeaders.EventId, Encoding.UTF8.GetBytes(@event.EventId) },
        };
        InjectTraceContext(activity, headers);

        var message = new Message<string, string> { Key = @event.MailId, Value = EventJson.Serialize(@event), Headers = headers };
        try
        {
            var result = await producer.ProduceAsync(Topics.MailEvents, message, cancellationToken);
            SummarizerTelemetry.SetDelivered(activity, result.TopicPartitionOffset);
            telemetry.EventPublished(TEvent.EventType);
            logger.LogInformation("Appended {EventId} at {TopicPartitionOffset}.", @event.EventId, result.TopicPartitionOffset);
        }
        catch (Exception e)
        {
            SummarizerTelemetry.SetFailed(activity, e);
            throw;
        }
    }

    public async Task DeadLetterAsync(ConsumeResult<string, string> source, Exception error, CancellationToken cancellationToken)
    {
        using var activity = SummarizerTelemetry.StartSend(Topics.MailEventsDeadLetter, source.Message.Key);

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
        telemetry.RecordDeadLettered(error.GetType().Name);
        logger.LogError("Dead-lettered {TopicPartitionOffset} after {ErrorType}.", source.TopicPartitionOffset, error.GetType().Name);
    }

    /// <summary>Adds W3C trace context (traceparent, tracestate), so a consumer can link its span to this one.</summary>
    private static void InjectTraceContext(Activity? activity, Headers headers) =>
        DistributedContextPropagator.Current.Inject(activity, headers,
            static (carrier, name, value) => ((Headers)carrier!).Add(name, Encoding.UTF8.GetBytes(value)));
}
