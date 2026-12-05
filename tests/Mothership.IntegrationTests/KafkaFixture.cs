using System.Text;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using DotNet.Testcontainers.Builders;
using Mothership.Contracts;
using Testcontainers.Kafka;

namespace Mothership.IntegrationTests;

/// <summary>One record as read back from a topic. Header values are UTF-8 strings.</summary>
public sealed record KafkaRecord(long Offset, string? Key, string? Value, IReadOnlyDictionary<string, string> Headers)
{
    public string? EventType => Headers.GetValueOrDefault(EventHeaders.EventType);

    public TEvent Event<TEvent>() => EventJson.Deserialize<TEvent>(Value!)!;
}

/// <summary>
/// A single-node Kafka 4.2 broker (KRaft, official <c>apache/kafka</c> image) with the topics
/// created by <c>deploy/kafka-init/create-topics.sh</c>, run inside the container.
/// </summary>
/// <remarks>Testcontainers Kafka module 4.17.0: https://github.com/testcontainers/testcontainers-dotnet/tree/4.17.0/src/Testcontainers.Kafka</remarks>
public sealed class KafkaFixture : IAsyncLifetime
{
    public const string Image = "apache/kafka:4.2.2";

    private readonly KafkaContainer container = new KafkaBuilder(Image)
        .WithResourceMapping(FilePath.Of(TestPaths.CreateTopicsScript), DirectoryPath.Of("/kafka-init"))
        .Build();

    /// <summary>Host and port for the apps, as in <c>ConnectionStrings__kafka</c>.</summary>
    public string BootstrapServers => $"{container.Hostname}:{container.GetMappedPublicPort(KafkaBuilder.KafkaPort)}";

    public async ValueTask InitializeAsync()
    {
        await container.StartAsync();
        // The container's internal listener, as the kafka-init container uses in Compose.
        var result = await container.ExecAsync(
            ["env", $"ConnectionStrings__kafka=localhost:{KafkaBuilder.BrokerPort}", "bash", "/kafka-init/create-topics.sh"]);
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"create-topics.sh failed: {result.Stderr}");
    }

    public ValueTask DisposeAsync() => container.DisposeAsync();

    /// <summary>Every record in partition 0 of <paramref name="topic"/>, from the beginning to the end.</summary>
    public IReadOnlyList<KafkaRecord> ReadAll(string topic)
    {
        var config = new ConsumerConfig
        {
            BootstrapServers = BootstrapServers,
            GroupId = "integration-tests-reader",
            EnableAutoCommit = false,
            EnablePartitionEof = true,
        };
        using var consumer = new ConsumerBuilder<string?, string?>(config).Build();
        consumer.Assign(new TopicPartitionOffset(topic, 0, Offset.Beginning));

        var records = new List<KafkaRecord>();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var result = consumer.Consume(TimeSpan.FromSeconds(1));
            if (result is null)
                continue;
            if (result.IsPartitionEOF)
                break;
            var headers = (result.Message.Headers ?? [])
                .GroupBy(h => h.Key)
                .ToDictionary(g => g.Key, g => Encoding.UTF8.GetString(g.Last().GetValueBytes()));
            records.Add(new KafkaRecord(result.Offset.Value, result.Message.Key, result.Message.Value, headers));
        }

        consumer.Close();
        return records;
    }

    /// <summary>Reads <paramref name="topic"/> until <paramref name="select"/> returns at least <paramref name="count"/> records.</summary>
    public Task<IReadOnlyList<KafkaRecord>> WaitForAsync(
        string topic, Func<KafkaRecord, bool> select, int count, string what, TimeSpan? timeout = null) =>
        Eventually.UntilAsync(
            () => Task.FromResult<IReadOnlyList<KafkaRecord>>([.. ReadAll(topic).Where(select)]),
            records => records.Count >= count,
            what,
            timeout);

    public async Task<long> ProduceAsync(string topic, string key, string? value, IReadOnlyDictionary<string, string> headers)
    {
        using var producer = new ProducerBuilder<string, string?>(new ProducerConfig { BootstrapServers = BootstrapServers }).Build();
        var kafkaHeaders = new Headers();
        foreach (var (name, headerValue) in headers)
            kafkaHeaders.Add(name, Encoding.UTF8.GetBytes(headerValue));
        var result = await producer.ProduceAsync(
            topic, new Message<string, string?> { Key = key, Value = value, Headers = kafkaHeaders }, TestContext.Current.CancellationToken);
        return result.Offset.Value;
    }

    /// <summary>Appends <paramref name="event"/> to <see cref="Topics.MailEvents"/> with the headers the apps write.</summary>
    public Task<long> ProduceEventAsync<TEvent>(TEvent @event) where TEvent : Contracts.Events.IMailEvent =>
        ProduceAsync(Topics.MailEvents, @event.MailId, EventJson.Serialize(@event), new Dictionary<string, string>
        {
            [EventHeaders.EventType] = TEvent.EventType,
            [EventHeaders.EventId] = @event.EventId,
        });

    /// <summary>The offset <paramref name="groupId"/> has committed for partition 0 of <paramref name="topic"/>, or null.</summary>
    public async Task<long?> CommittedOffsetAsync(string groupId, string topic)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = BootstrapServers }).Build();
        var results = await admin.ListConsumerGroupOffsetsAsync(
            [new ConsumerGroupTopicPartitions(groupId, [new TopicPartition(topic, 0)])]);
        var offset = results.Single().Partitions.Single().Offset;
        return offset == Offset.Unset ? null : offset.Value;
    }

    /// <summary>Waits until <paramref name="groupId"/> has committed past <paramref name="offset"/>.</summary>
    public Task WaitForCommitPastAsync(string groupId, string topic, long offset) =>
        Eventually.UntilAsync(
            () => CommittedOffsetAsync(groupId, topic),
            committed => committed > offset,
            $"{groupId} to commit past offset {offset} of {topic}");
}
