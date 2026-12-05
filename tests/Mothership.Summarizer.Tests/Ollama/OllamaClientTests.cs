using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Mothership.Summarizer.Configuration;
using Mothership.Summarizer.Ollama;
using Mothership.Summarizer.Summarization;

namespace Mothership.Summarizer.Tests.Ollama;

internal sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<(string Path, JsonObject Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
        Requests.Add((request.RequestUri!.AbsolutePath, body));
        return respond(request);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

public class OllamaClientTests
{
    private static OllamaClient Client(StubHandler handler) => new(
        new HttpClient(handler) { BaseAddress = new Uri("http://localhost:11434/") },
        Options.Create(new LlmOptions { Model = "qwen3.5:9b", DecisionModel = "pplx-decider-flash", ContextTokens = 12_288, MaxOutputTokens = 200 }),
        TestTelemetry.Create(),
        Options.Create(new TelemetryOptions()));

    [Fact]
    public async Task Summary_request_disables_thinking_and_constrains_the_output()
    {
        var handler = new StubHandler(_ => StubHandler.Json("""{"message": {"content": "{\"summary\": \"Hi.\"}"}, "done_reason": "stop"}"""));

        var content = await Client(handler).SummarizeAsync("instructions", "EMAIL START\nx\nEMAIL END", TestContext.Current.CancellationToken);

        Assert.Equal("""{"summary": "Hi."}""", content);
        var (path, body) = Assert.Single(handler.Requests);
        Assert.Equal("/api/chat", path);
        Assert.Equal("qwen3.5:9b", (string?)body["model"]);
        Assert.False((bool)body["think"]!);
        Assert.False((bool)body["stream"]!);
        Assert.Equal(0, (int)body["options"]!["temperature"]!);
        Assert.Equal(200, (int)body["options"]!["num_predict"]!);
        Assert.False((bool)body["format"]!["additionalProperties"]!);
        Assert.Equal("system", (string?)body["messages"]![0]!["role"]);
        Assert.Equal("user", (string?)body["messages"]![1]!["role"]);
    }

    [Fact]
    public async Task Decision_request_sends_state_and_questions()
    {
        var handler = new StubHandler(_ => StubHandler.Json($$"""{"model": "pplx-decider-flash", "answers": {{TestMail.DentistAnswers}}}"""));

        var answers = await Client(handler).DecideAsync("Subject: x", MailPrompt.DecisionQuestions, TestContext.Current.CancellationToken);

        Assert.Equal("health", answers["category"].Choice);
        Assert.Equal(0.77, answers["action_needed"].Noul);
        var (path, body) = Assert.Single(handler.Requests);
        Assert.Equal("/v1/systemone", path);
        Assert.Equal("pplx-decider-flash", (string?)body["model"]);
        Assert.Equal("Subject: x", (string?)body["state"]);
        Assert.Equal(5, body["questions"]!.AsObject().Count);
        Assert.Equal("choice", (string?)body["questions"]!["category"]!["type"]);
        Assert.Equal("Bills, receipts, banking and payments", (string?)body["questions"]!["category"]!["criteria"]!["finance"]);
        Assert.Equal(3, body["questions"]!["urgency"]!["criteria"]!.AsArray().Count);
    }

    [Fact]
    public async Task A_number_sent_as_text_is_invalid_output()
    {
        var handler = new StubHandler(_ => StubHandler.Json("""{"answers": {"phishing": {"type": "noul", "noul": "0.9"}}}"""));

        await Assert.ThrowsAsync<InvalidModelOutputException>(() =>
            Client(handler).DecideAsync("s", MailPrompt.DecisionQuestions, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_decision_response_without_answers_is_invalid_output()
    {
        var handler = new StubHandler(_ => StubHandler.Json("""{"model": "pplx-decider-flash"}"""));

        await Assert.ThrowsAsync<InvalidModelOutputException>(() =>
            Client(handler).DecideAsync("s", MailPrompt.DecisionQuestions, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_cut_off_summary_is_invalid_output()
    {
        var handler = new StubHandler(_ => StubHandler.Json("""{"message": {"content": "{\"summary\": \"Hi"}, "done_reason": "length"}"""));

        await Assert.ThrowsAsync<InvalidModelOutputException>(() =>
            Client(handler).SummarizeAsync("i", "x", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task An_error_status_means_the_model_is_unavailable(HttpStatusCode status)
    {
        var handler = new StubHandler(_ => StubHandler.Json("{}", status));

        await Assert.ThrowsAsync<ModelUnavailableException>(() =>
            Client(handler).DecideAsync("s", MailPrompt.DecisionQuestions, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_connection_failure_means_the_model_is_unavailable()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("refused"));

        await Assert.ThrowsAsync<ModelUnavailableException>(() =>
            Client(handler).SummarizeAsync("i", "x", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_body_that_is_not_json_is_invalid_output()
    {
        var handler = new StubHandler(_ => StubHandler.Json("<html>"));

        await Assert.ThrowsAsync<InvalidModelOutputException>(() =>
            Client(handler).DecideAsync("s", MailPrompt.DecisionQuestions, TestContext.Current.CancellationToken));
    }
}
