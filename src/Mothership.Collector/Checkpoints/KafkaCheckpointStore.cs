using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mothership.Collector.Configuration;
using Mothership.Collector.Telemetry;
using Mothership.Contracts;

namespace Mothership.Collector.Checkpoints;

/// <summary>
/// Keeps checkpoints in the compacted topic <see cref="Topics.CollectorState"/>, keyed by account.
/// Loading reads the topic from the beginning to the end and keeps the last value for the account.
/// </summary>
/// <remarks>Confluent.Kafka 2.16.0: https://docs.confluent.io/kafka-clients/dotnet/current/overview.html</remarks>
public sealed class KafkaCheckpointStore(
    IProducer<string, string> producer,
    IOptions<KafkaOptions> kafkaOptions,
    IOptions<ImapOptions> imapOptions,
    ILogger<KafkaCheckpointStore> logger) : ICheckpointStore
{
    // The topic has one partition; see deploy/kafka-init/create-topics.sh.
    private static readonly TopicPartition StatePartition = new(Topics.CollectorState, 0);

    private string Account => imapOptions.Value.AccountId;

    public Task<CollectorCheckpoint?> LoadAsync(CancellationToken cancellationToken) =>
        Task.Run(() => Load(cancellationToken), cancellationToken);

    public async Task SaveAsync(CollectorCheckpoint checkpoint, CancellationToken cancellationToken)
    {
        var message = new Message<string, string>
        {
            Key = Account,
            Value = JsonSerializer.Serialize(checkpoint, EventJson.Options),
        };
        using var activity = CollectorTelemetry.StartSend(Topics.CollectorState, Account);
        try
        {
            var result = await producer.ProduceAsync(Topics.CollectorState, message, cancellationToken);
            CollectorTelemetry.SetDelivered(activity, result.TopicPartitionOffset);
        }
        catch (Exception e)
        {
            CollectorTelemetry.SetFailed(activity, e);
            throw;
        }
        logger.LogDebug("Saved checkpoint {UidValidity}/{LastUid}.", checkpoint.UidValidity, checkpoint.LastUid);
    }

    private CollectorCheckpoint? Load(CancellationToken cancellationToken)
    {
        using var activity = CollectorTelemetry.ActivitySource.StartActivity("load checkpoint");
        activity?.SetTag("messaging.system", "kafka");
        activity?.SetTag("messaging.destination.name", Topics.CollectorState);

        var config = new ConsumerConfig
        {
            BootstrapServers = kafkaOptions.Value.BootstrapServers,
            // Required by the client. The partition is assigned directly, so the group is never joined and nothing is committed.
            GroupId = "collector",
            EnableAutoCommit = false,
            EnablePartitionEof = true,
        };
        using var consumer = new ConsumerBuilder<string, string>(config).Build();
        consumer.Assign(new TopicPartitionOffset(StatePartition, Offset.Beginning));

        CollectorCheckpoint? latest = null;
        while (true)
        {
            var result = consumer.Consume(cancellationToken);
            if (result.IsPartitionEOF)
                break;
            if (result.Message.Key != Account)
                continue;

            latest = result.Message.Value is null
                ? null
                : JsonSerializer.Deserialize<CollectorCheckpoint>(result.Message.Value, EventJson.Options)
                    ?? throw new InvalidDataException($"Checkpoint at offset {result.Offset} is empty.");
        }

        consumer.Close();
        return latest;
    }
}
