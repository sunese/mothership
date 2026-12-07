using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Mothership.Contracts;
using Mothership.Contracts.Events;

namespace Mothership.IntegrationTests.Summarizer;

/// <summary>
/// The summarizer process against a real broker and a stub Ollama. The tests share one broker and
/// run one after another; each uses its own mail ids, so earlier records do not affect it.
/// </summary>
public sealed class SummarizerTests(KafkaFixture kafka) : IClassFixture<KafkaFixture>
{
    private const string GroupId = "summarizer";
    private const string Model = "stub-llm";
    private const string DecisionModel = "stub-decider";
    private const int MaxOutputTokens = 123;

    private AppProcess StartSummarizer(string endpoint) =>
        AppProcess.Start(TestPaths.SummarizerDll, new Dictionary<string, string>
        {
            ["DOTNET_ENVIRONMENT"] = "Production",
            ["ConnectionStrings__kafka"] = kafka.BootstrapServers,
            ["Mail__Enabled"] = "true",
            ["Llm__Endpoint"] = endpoint,
            ["Llm__Model"] = Model,
            ["Llm__DecisionModel"] = DecisionModel,
            ["Llm__MaxOutputTokens"] = MaxOutputTokens.ToString(),
            ["Llm__TimeoutSeconds"] = "5",
            ["Llm__RetryDelaySeconds"] = "0",
        });

    private Task<IReadOnlyList<KafkaRecord>> WaitForEventAsync(string mailId, string eventType) =>
        kafka.WaitForAsync(Topics.MailEvents, r => r.Key == mailId && r.EventType == eventType, 1, $"{eventType} for {mailId}");

    private static IReadOnlyList<StubRequest> RequestsFor(StubOllama stub, string mailId, string path) =>
        [.. stub.Requests.Where(r => r.Path == path && r.MailText.Contains(mailId, StringComparison.Ordinal))];

    [Fact]
    public async Task Summarizes_a_collected_mail_and_appends_MailSummarized()
    {
        await using var stub = await StubOllama.StartAsync();
        await using var summarizer = StartSummarizer(stub.Endpoint);
        var collected = TestEvents.Collected(TestEvents.NewMailId());

        await kafka.ProduceEventAsync(collected);
        var record = Assert.Single(await WaitForEventAsync(collected.MailId, MailSummarized.EventType));

        Assert.Equal($"{collected.MailId}.summarized", record.Headers[EventHeaders.EventId]);
        var summarized = record.Event<MailSummarized>();
        Assert.Equal($"{collected.MailId}.summarized", summarized.EventId);
        Assert.Equal(collected.AccountId, summarized.AccountId);
        Assert.Equal(collected.CorrelationId, summarized.CorrelationId);
        Assert.Equal(collected.EventId, summarized.CausationId);
        Assert.Equal(StubOllama.DefaultSummary, summarized.Summary);
        Assert.Equal(MailCategory.Health, summarized.Category);
        Assert.Equal(MailUrgency.Normal, summarized.Urgency);
        Assert.True(summarized.ActionNeeded);
        Assert.False(summarized.Phishing);
        Assert.False(summarized.AiInstructions);
        Assert.Equal(Model, summarized.Model);
        Assert.Equal(DecisionModel, summarized.DecisionModel);
        Assert.Equal(1, summarized.PromptVersion);
    }

    [Fact]
    public async Task Calls_Ollama_once_per_model_without_tools_or_thinking()
    {
        await using var stub = await StubOllama.StartAsync();
        await using var summarizer = StartSummarizer(stub.Endpoint);
        var collected = TestEvents.Collected(TestEvents.NewMailId());

        await kafka.ProduceEventAsync(collected);
        await WaitForEventAsync(collected.MailId, MailSummarized.EventType);

        var decide = Assert.Single(RequestsFor(stub, collected.MailId, StubOllama.DecidePath)).Body;
        Assert.Equal(DecisionModel, decide.GetProperty("model").GetString());
        Assert.Equal(
            ["action_needed", "ai_instructions", "category", "phishing", "urgency"],
            decide.GetProperty("questions").EnumerateObject().Select(q => q.Name).Order());

        var chat = Assert.Single(RequestsFor(stub, collected.MailId, StubOllama.ChatPath)).Body;
        Assert.Equal(Model, chat.GetProperty("model").GetString());
        Assert.False(chat.GetProperty("stream").GetBoolean());
        Assert.False(chat.GetProperty("think").GetBoolean());
        Assert.False(chat.TryGetProperty("tools", out _));
        Assert.Equal(JsonValueKind.Object, chat.GetProperty("format").ValueKind);
        Assert.Equal(0, chat.GetProperty("options").GetProperty("temperature").GetDouble());
        Assert.Equal(MaxOutputTokens, chat.GetProperty("options").GetProperty("num_predict").GetInt32());
        Assert.Equal(["system", "user"], chat.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("role").GetString()));
    }

    [Fact]
    public async Task Appends_SummarizationFailed_when_Ollama_is_down()
    {
        await using var summarizer = StartSummarizer($"http://127.0.0.1:{ClosedPort()}");
        var collected = TestEvents.Collected(TestEvents.NewMailId());

        await kafka.ProduceEventAsync(collected);
        var record = Assert.Single(await WaitForEventAsync(collected.MailId, SummarizationFailed.EventType));

        var failed = record.Event<SummarizationFailed>();
        Assert.Equal($"{collected.MailId}.summarization-failed", failed.EventId);
        Assert.Equal(collected.EventId, failed.CausationId);
        Assert.Equal(SummarizationFailureReason.ModelUnavailable, failed.Reason);
        Assert.Equal(3, failed.Attempts);
        Assert.DoesNotContain(kafka.ReadAll(Topics.MailEvents), r => r.Key == collected.MailId && r.EventType == MailSummarized.EventType);
    }

    [Fact]
    public async Task Appends_SummarizationFailed_when_Ollama_returns_an_error_status()
    {
        await using var stub = await StubOllama.StartAsync();
        stub.StatusCode = 500;
        await using var summarizer = StartSummarizer(stub.Endpoint);
        var collected = TestEvents.Collected(TestEvents.NewMailId());

        await kafka.ProduceEventAsync(collected);
        var failed = (await WaitForEventAsync(collected.MailId, SummarizationFailed.EventType)).Single().Event<SummarizationFailed>();

        Assert.Equal(SummarizationFailureReason.ModelUnavailable, failed.Reason);
        Assert.Equal(3, RequestsFor(stub, collected.MailId, StubOllama.DecidePath).Count);
    }

    [Theory]
    [InlineData("this is not json")]
    [InlineData("""{"summary": "Fine.", "category": "finance"}""")]
    [InlineData("""{"summary": "Pay now at https://pay.example"}""")]
    [InlineData("""{"summary": "<b>Pay now</b>"}""")]
    public async Task Appends_SummarizationFailed_after_three_invalid_answers(string chatContent)
    {
        await using var stub = await StubOllama.StartAsync();
        stub.ChatContent = chatContent;
        await using var summarizer = StartSummarizer(stub.Endpoint);
        var collected = TestEvents.Collected(TestEvents.NewMailId());

        await kafka.ProduceEventAsync(collected);
        var failed = (await WaitForEventAsync(collected.MailId, SummarizationFailed.EventType)).Single().Event<SummarizationFailed>();

        Assert.Equal(SummarizationFailureReason.InvalidOutput, failed.Reason);
        Assert.Equal(3, failed.Attempts);
        Assert.Equal(3, RequestsFor(stub, collected.MailId, StubOllama.ChatPath).Count);
    }

    [Fact]
    public async Task Dead_letters_a_poison_event_and_continues_with_the_next()
    {
        await using var stub = await StubOllama.StartAsync();
        await using var summarizer = StartSummarizer(stub.Endpoint);
        var poisonKey = TestEvents.NewMailId();
        var next = TestEvents.Collected(TestEvents.NewMailId());

        var poisonOffset = await kafka.ProduceAsync(Topics.MailEvents, poisonKey, "{ not json", new Dictionary<string, string>
        {
            [EventHeaders.EventType] = MailCollected.EventType,
            [EventHeaders.EventId] = $"{poisonKey}.collected",
        });
        await kafka.ProduceEventAsync(next);

        var deadLetter = Assert.Single(await kafka.WaitForAsync(
            Topics.MailEventsDeadLetter, r => r.Key == poisonKey, 1, $"dead letter for {poisonKey}"));
        Assert.Equal("{ not json", deadLetter.Value);
        Assert.Equal(MailCollected.EventType, deadLetter.EventType);
        Assert.Equal(Topics.MailEvents, deadLetter.Headers["source-topic"]);
        Assert.Equal(poisonOffset.ToString(), deadLetter.Headers["source-offset"]);
        Assert.Equal(nameof(JsonException), deadLetter.Headers["error-type"]);

        await WaitForEventAsync(next.MailId, MailSummarized.EventType);
        await kafka.WaitForCommitPastAsync(GroupId, Topics.MailEvents, poisonOffset);
        Assert.DoesNotContain(kafka.ReadAll(Topics.MailEvents), r => r.Key == poisonKey && r.EventType != MailCollected.EventType);
    }

    [Fact]
    public async Task Ignores_unknown_event_types_and_commits_past_them()
    {
        await using var stub = await StubOllama.StartAsync();
        await using var summarizer = StartSummarizer(stub.Endpoint);
        var key = TestEvents.NewMailId();

        var offset = await kafka.ProduceAsync(Topics.MailEvents, key, """{"mailId": "x", "futureField": 1}""", new Dictionary<string, string>
        {
            [EventHeaders.EventType] = "MailArchived",
            [EventHeaders.EventId] = $"{key}.archived",
        });

        await kafka.WaitForCommitPastAsync(GroupId, Topics.MailEvents, offset);
        Assert.Single(kafka.ReadAll(Topics.MailEvents), r => r.Key == key);
        Assert.DoesNotContain(kafka.ReadAll(Topics.MailEventsDeadLetter), r => r.Key == key);
        Assert.DoesNotContain(stub.Requests, r => r.MailText.Contains(key, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Resumes_after_a_restart_without_summarizing_a_mail_again()
    {
        await using var stub = await StubOllama.StartAsync();
        var first = TestEvents.Collected(TestEvents.NewMailId());
        var second = TestEvents.Collected(TestEvents.NewMailId());

        await using (var summarizer = StartSummarizer(stub.Endpoint))
        {
            var firstOffset = await kafka.ProduceEventAsync(first);
            await WaitForEventAsync(first.MailId, MailSummarized.EventType);
            await kafka.WaitForCommitPastAsync(GroupId, Topics.MailEvents, firstOffset);
            await summarizer.StopAsync();
        }

        await using (StartSummarizer(stub.Endpoint))
        {
            await kafka.ProduceEventAsync(second);
            await WaitForEventAsync(second.MailId, MailSummarized.EventType);
        }

        Assert.Single(kafka.ReadAll(Topics.MailEvents), r => r.Key == first.MailId && r.EventType == MailSummarized.EventType);
        Assert.Single(RequestsFor(stub, first.MailId, StubOllama.ChatPath));
    }

    [Theory]
    [InlineData("http://8.8.8.8:11434")]
    [InlineData("http://[2001:4860:4860::8888]:11434")]
    public async Task Refuses_to_start_with_an_endpoint_outside_the_local_network(string endpoint)
    {
        await using var summarizer = StartSummarizer(endpoint);

        var exitCode = await summarizer.WaitForExitAsync();

        Assert.NotEqual(0, exitCode);
        Assert.Contains("must resolve only to loopback or private network addresses", summarizer.Output);
    }

    [Fact]
    public async Task Exits_without_summarizing_when_mail_is_off()
    {
        await using var stub = await StubOllama.StartAsync();
        var collected = TestEvents.Collected(TestEvents.NewMailId());
        await kafka.ProduceEventAsync(collected);

        await using var summarizer = AppProcess.Start(TestPaths.SummarizerDll, new Dictionary<string, string>
        {
            ["DOTNET_ENVIRONMENT"] = "Production",
            ["ConnectionStrings__kafka"] = kafka.BootstrapServers,
            ["Llm__Endpoint"] = stub.Endpoint,
            ["Llm__Model"] = Model,
            ["Llm__DecisionModel"] = DecisionModel,
        });

        Assert.Equal(0, await summarizer.WaitForExitAsync());
        Assert.Contains("Mail is off", summarizer.Output);
        Assert.Empty(stub.Requests);
    }

    /// <summary>A loopback port nothing listens on.</summary>
    private static int ClosedPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
