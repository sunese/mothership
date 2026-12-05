using System.Diagnostics;
using System.Text;
using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Mothership.Contracts;
using Mothership.Summarizer.Configuration;
using Mothership.Summarizer.Ollama;
using Mothership.Summarizer.Summarization;
using Mothership.Summarizer.Telemetry;
using Mothership.Summarizer.Tests.Ollama;
using Mothership.Summarizer.Tests.Summarization;

namespace Mothership.Summarizer.Tests.Telemetry;

public class TelemetryTests
{
    private const string Secret = "Sygdomshistorik: diabetes type 2";

    private static OllamaClient Client(StubHandler handler, string model, bool captureContent = false) => new(
        new HttpClient(handler) { BaseAddress = new Uri("http://localhost:11434/") },
        Options.Create(new LlmOptions { Model = model, DecisionModel = model, MaxOutputTokens = 200 }),
        TestTelemetry.Create(),
        Options.Create(new TelemetryOptions { CaptureModelContent = captureContent }));

    [Fact]
    public async Task Captured_chat_content_uses_the_gen_ai_parts_format()
    {
        using var recorder = new TelemetryRecorder();
        var handler = new StubHandler(_ => StubHandler.Json(
            """{"message": {"content": "{\"summary\": \"Hi.\"}"}, "done_reason": "stop"}"""));

        await Client(handler, "capture-chat-model", captureContent: true)
            .SummarizeAsync("Be brief.", Secret, TestContext.Current.CancellationToken);

        var span = Assert.Single(recorder.ModelSpans("capture-chat-model"));
        Assert.Equal("""[{"type":"text","content":"Be brief."}]""", span.GetTagItem("gen_ai.system_instructions"));
        var input = System.Text.Json.JsonDocument.Parse((string)span.GetTagItem("gen_ai.input.messages")!).RootElement[0];
        Assert.Equal("user", input.GetProperty("role").GetString());
        Assert.Equal(Secret, input.GetProperty("parts")[0].GetProperty("content").GetString());
        var output = System.Text.Json.JsonDocument.Parse((string)span.GetTagItem("gen_ai.output.messages")!).RootElement[0];
        Assert.Equal("assistant", output.GetProperty("role").GetString());
        Assert.Equal("""{"summary": "Hi."}""", output.GetProperty("parts")[0].GetProperty("content").GetString());
    }

    [Fact]
    public async Task Captured_decision_content_holds_questions_mail_and_answers()
    {
        using var recorder = new TelemetryRecorder();
        var handler = new StubHandler(_ => StubHandler.Json($$$"""{"answers": {{{TestMail.DentistAnswers}}}}"""));

        await Client(handler, "capture-decide-model", captureContent: true)
            .DecideAsync(Secret, MailPrompt.DecisionQuestions, TestContext.Current.CancellationToken);

        var span = Assert.Single(recorder.ModelSpans("capture-decide-model"));
        Assert.Contains("Which category does this email belong to?", (string)span.GetTagItem("gen_ai.system_instructions")!);
        Assert.Contains(Secret, (string)span.GetTagItem("gen_ai.input.messages")!);
        Assert.Contains("health", (string)span.GetTagItem("gen_ai.output.messages")!);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Capturing_content_is_refused_outside_development(string environment) =>
        Assert.True(new TelemetryOptionsValidator(new TestEnvironment(environment))
            .Validate(null, new TelemetryOptions { CaptureModelContent = true }).Failed);

    [Fact]
    public void Capturing_content_is_allowed_in_development_and_off_is_always_allowed()
    {
        Assert.True(new TelemetryOptionsValidator(new TestEnvironment("Development"))
            .Validate(null, new TelemetryOptions { CaptureModelContent = true }).Succeeded);
        Assert.True(new TelemetryOptionsValidator(new TestEnvironment("Production"))
            .Validate(null, new TelemetryOptions()).Succeeded);
    }

    private sealed class TestEnvironment(string name) : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Mothership.Summarizer";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private static IEnumerable<string> AllTagText(Activity span) =>
        span.TagObjects.Select(t => $"{t.Key}={t.Value}")
            .Concat(span.Events.SelectMany(e => e.Tags.Select(t => $"{t.Key}={t.Value}")));

    [Fact]
    public async Task Chat_call_gets_a_gen_ai_client_span_with_usage_and_no_content()
    {
        using var recorder = new TelemetryRecorder();
        var handler = new StubHandler(_ => StubHandler.Json(
            """{"message": {"content": "{\"summary\": \"Hi.\"}"}, "done_reason": "stop", "prompt_eval_count": 412, "eval_count": 27}"""));

        await Client(handler, "chat-span-model").SummarizeAsync("instructions", $"EMAIL START\n{Secret}\nEMAIL END", TestContext.Current.CancellationToken);

        var span = Assert.Single(recorder.ModelSpans("chat-span-model"));
        Assert.Equal("chat chat-span-model", span.DisplayName);
        Assert.Equal(ActivityKind.Client, span.Kind);
        Assert.Equal("chat", span.GetTagItem("gen_ai.operation.name"));
        Assert.Equal("ollama", span.GetTagItem("gen_ai.provider.name"));
        Assert.Equal(412L, span.GetTagItem("gen_ai.usage.input_tokens"));
        Assert.Equal(27L, span.GetTagItem("gen_ai.usage.output_tokens"));
        Assert.Equal(new[] { "stop" }, span.GetTagItem("gen_ai.response.finish_reasons"));
        Assert.Equal("localhost", span.GetTagItem("server.address"));
        Assert.Equal(ActivityStatusCode.Unset, span.Status);
        Assert.DoesNotContain(AllTagText(span), t => t.Contains(Secret) || t.Contains("Hi."));
    }

    [Fact]
    public async Task Chat_call_records_duration_and_token_metrics()
    {
        using var recorder = new TelemetryRecorder();
        var handler = new StubHandler(_ => StubHandler.Json(
            """{"message": {"content": "{\"summary\": \"Hi.\"}"}, "done_reason": "stop", "prompt_eval_count": 412, "eval_count": 27}"""));

        await Client(handler, "chat-metric-model").SummarizeAsync("i", "x", TestContext.Current.CancellationToken);

        Assert.Single(recorder.Values("gen_ai.client.operation.duration", "chat-metric-model"));
        Assert.Equal([412], recorder.Values("gen_ai.client.inference.usage.input_tokens", "chat-metric-model"));
        Assert.Equal([27], recorder.Values("gen_ai.client.inference.usage.output_tokens", "chat-metric-model"));
    }

    [Fact]
    public async Task Decision_call_gets_a_decide_span_with_input_tokens()
    {
        using var recorder = new TelemetryRecorder();
        var handler = new StubHandler(_ => StubHandler.Json(
            $$$"""{"answers": {{{TestMail.DentistAnswers}}}, "usage": {"input_tokens": 572, "output_tokens": 0}}"""));

        await Client(handler, "decide-span-model").DecideAsync(Secret, MailPrompt.DecisionQuestions, TestContext.Current.CancellationToken);

        var span = Assert.Single(recorder.ModelSpans("decide-span-model"));
        Assert.Equal("decide decide-span-model", span.DisplayName);
        Assert.Equal(572L, span.GetTagItem("gen_ai.usage.input_tokens"));
        Assert.DoesNotContain(AllTagText(span), t => t.Contains(Secret));
    }

    [Fact]
    public async Task Failed_call_sets_error_type_on_span_and_duration()
    {
        using var recorder = new TelemetryRecorder();
        var handler = new StubHandler(_ => StubHandler.Json("{}", System.Net.HttpStatusCode.InternalServerError));

        await Assert.ThrowsAsync<ModelUnavailableException>(() =>
            Client(handler, "failing-model").SummarizeAsync("i", "x", TestContext.Current.CancellationToken));

        var span = Assert.Single(recorder.ModelSpans("failing-model"));
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Equal(nameof(ModelUnavailableException), span.GetTagItem("error.type"));
        var duration = Assert.Single(recorder.Measurements, m => m.Instrument == "gen_ai.client.operation.duration"
            && m.Tags.Any(t => t.Key == "gen_ai.request.model" && (string?)t.Value == "failing-model"));
        Assert.Contains(duration.Tags, t => t.Key == "error.type" && (string?)t.Value == nameof(ModelUnavailableException));
    }

    [Fact]
    public async Task Summarize_mail_span_carries_the_decision_but_no_mail_text()
    {
        using var recorder = new TelemetryRecorder();
        var models = new FakeModelClient();
        models.Decisions.Enqueue(TestMail.DentistAnswers);
        models.Summaries.Enqueue("""{"summary": "A reminder."}""");
        var summarizer = new MailSummarizer(models,
            Options.Create(new LlmOptions { Model = "m", DecisionModel = "d", RetryDelaySeconds = 0 }),
            new FixedTimeProvider(TestMail.Now), TestTelemetry.Create(), NullLogger<MailSummarizer>.Instance);
        var mail = TestMail.Collected(body: Secret) with { MailId = "telemetry-mail" };

        await summarizer.SummarizeAsync(mail, TestContext.Current.CancellationToken);

        var span = Assert.Single(recorder.Spans, s => (string?)s.GetTagItem("mothership.mail.id") == "telemetry-mail");
        Assert.Equal("summarize mail", span.DisplayName);
        Assert.Equal("summarized", span.GetTagItem("mothership.summarizer.outcome"));
        Assert.Equal("Health", span.GetTagItem("mothership.mail.category"));
        Assert.Equal(1, span.GetTagItem("mothership.summarizer.attempts"));
        Assert.DoesNotContain(AllTagText(span), t => t.Contains(Secret) || t.Contains("A reminder."));
    }

    [Fact]
    public void Process_span_links_to_the_producer_instead_of_using_it_as_parent()
    {
        using var recorder = new TelemetryRecorder();
        const string traceParent = "00-8e3a6480134e8ddac4fac0b11b000b05-de921370f05b1914-01";
        var record = new ConsumeResult<string, string>
        {
            Topic = Topics.MailEvents,
            Partition = new Partition(0),
            Offset = new Offset(4),
            Message = new Message<string, string>
            {
                Key = "link-mail",
                Value = "{}",
                Headers = new Headers { { "traceparent", Encoding.UTF8.GetBytes(traceParent) } },
            },
        };

        using (var span = SummarizerTelemetry.StartProcess(record))
        {
            Assert.NotNull(span);
            Assert.NotEqual("8e3a6480134e8ddac4fac0b11b000b05", span.TraceId.ToHexString());
            var link = Assert.Single(span.Links);
            Assert.Equal("8e3a6480134e8ddac4fac0b11b000b05", link.Context.TraceId.ToHexString());
            Assert.Equal(ActivityKind.Consumer, span.Kind);
            Assert.Equal(4L, span.GetTagItem("messaging.kafka.offset"));
        }
    }

    [Theory]
    [InlineData("http://localhost:4317")]
    [InlineData("https://127.0.0.1:21000")]
    [InlineData("http://192.168.1.20:4318/v1/traces")]
    public async Task Local_otlp_endpoints_are_accepted(string endpoint) =>
        await OtlpEndpoints.RequireLocalAsync(new Dictionary<string, string> { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = endpoint });

    [Theory]
    [InlineData("OTEL_EXPORTER_OTLP_ENDPOINT", "https://8.8.8.8:4317")]
    [InlineData("OTEL_EXPORTER_OTLP_TRACES_ENDPOINT", "https://[2606:4700::1111]/v1/traces")]
    [InlineData("OTEL_EXPORTER_OTLP_LOGS_ENDPOINT", "not a url")]
    public async Task Otlp_endpoints_outside_the_local_network_fail_startup(string name, string endpoint) =>
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OtlpEndpoints.RequireLocalAsync(new Dictionary<string, string> { [name] = endpoint }));

    [Fact]
    public void Only_set_otlp_variables_are_checked()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://localhost:4317",
                ["OTEL_EXPORTER_OTLP_TRACES_ENDPOINT"] = "",
            })
            .Build();

        Assert.Equal(["OTEL_EXPORTER_OTLP_ENDPOINT"], OtlpEndpoints.Configured(configuration).Keys);
    }
}
