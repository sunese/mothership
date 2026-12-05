using System.Text;
using Confluent.Kafka;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mothership.Contracts;
using Mothership.Contracts.Events;
using Mothership.Summarizer.Events;
using Mothership.Summarizer.Telemetry;

namespace Mothership.Summarizer;

/// <summary>
/// Consumes <see cref="Topics.MailEvents"/> as the consumer group <see cref="GroupId"/> and commits
/// each offset only after its record is handled. A record that fails <see cref="MaxHandlingAttempts"/>
/// times is dead-lettered and committed past, so it never blocks the topic.
/// </summary>
/// <remarks>Confluent.Kafka 2.16.0 consumer: https://docs.confluent.io/kafka-clients/dotnet/current/overview.html</remarks>
public sealed class SummarizerBackgroundService(
    IConsumer<string, string> consumer,
    MailEventHandler handler,
    IEventPublisher publisher,
    ILogger<SummarizerBackgroundService> logger) : BackgroundService
{
    public const string GroupId = "summarizer";
    public const int MaxHandlingAttempts = 3;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Consume blocks; leave the host's startup path first.
        await Task.Yield();
        consumer.Subscribe(Topics.MailEvents);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var record = consumer.Consume(stoppingToken);
                await HandleWithRetriesAsync(record, stoppingToken);
                consumer.Commit(record);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            consumer.Close();
        }
    }

    private async Task HandleWithRetriesAsync(ConsumeResult<string, string> record, CancellationToken stoppingToken)
    {
        var eventType = Header(record, EventHeaders.EventType);
        // Only records the summarizer acts on get a span; skipped event types would only add noise.
        using var activity = eventType == MailCollected.EventType ? SummarizerTelemetry.StartProcess(record) : null;
        activity?.SetTag("mothership.event.type", eventType);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await handler.HandleAsync(eventType, record.Message.Value, stoppingToken);
                return;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogWarning("Handling {TopicPartitionOffset} failed on attempt {Attempt}: {ErrorType}",
                    record.TopicPartitionOffset, attempt, e.GetType().Name);
                if (attempt == MaxHandlingAttempts)
                {
                    SummarizerTelemetry.SetFailed(activity, e);
                    await publisher.DeadLetterAsync(record, e, stoppingToken);
                    return;
                }
            }
        }
    }

    private static string? Header(ConsumeResult<string, string> record, string key) =>
        record.Message.Headers?.TryGetLastBytes(key, out var bytes) == true ? Encoding.UTF8.GetString(bytes) : null;
}
