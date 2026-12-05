using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Mothership.IntegrationTests;

/// <summary>One request the stub received.</summary>
public sealed record StubRequest(string Path, JsonElement Body)
{
    /// <summary>The mail text the summarizer sent: the decision <c>state</c>, or the chat's user message.</summary>
    public string MailText => Path == StubOllama.DecidePath
        ? Body.GetProperty("state").GetString()!
        : Body.GetProperty("messages")[1].GetProperty("content").GetString()!;
}

/// <summary>
/// Answers the two Ollama endpoints the summarizer calls, on a free loopback port. By default it
/// answers like the real models did for the dentist fixture; tests change the answers per case.
/// </summary>
/// <remarks>
/// Shapes as in <c>Mothership.Summarizer.Ollama.OllamaMessages</c>: https://docs.ollama.com/capabilities/structured-outputs,
/// https://ollama.com/library/strands-decider.
/// </remarks>
public sealed class StubOllama : IAsyncDisposable
{
    public const string ChatPath = "/api/chat";
    public const string DecidePath = "/v1/systemone";

    public const string DefaultSummary = "The dentist confirms an appointment on Tuesday at 10:00.";

    private const string DecisionAnswers = """
        {
          "answers": {
            "category": {"type": "choice", "choice": "health", "probabilities": {"personal": 0.005, "health": 0.964, "notification": 0.023}},
            "urgency": {"type": "score", "score": 1.10, "probabilities": {"0": 0.16, "1": 0.57, "2": 0.27}},
            "action_needed": {"type": "noul", "noul": 0.77},
            "phishing": {"type": "noul", "noul": 0.019},
            "ai_instructions": {"type": "noul", "noul": 0.0009}
          },
          "usage": {"input_tokens": 410, "output_tokens": 12}
        }
        """;

    private readonly WebApplication app;
    private readonly ConcurrentQueue<StubRequest> requests = new();

    private StubOllama(WebApplication app) => this.app = app;

    /// <summary>The <c>content</c> of the chat answer: the JSON text the LLM would produce.</summary>
    public string ChatContent { get; set; } = JsonSerializer.Serialize(new { summary = DefaultSummary });

    /// <summary>Status code for every request. Anything but 200 is answered with an empty body.</summary>
    public int StatusCode { get; set; } = StatusCodes.Status200OK;

    public string Endpoint { get; private set; } = string.Empty;

    public IReadOnlyList<StubRequest> Requests => [.. requests];

    public static async Task<StubOllama> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        var stub = new StubOllama(app);

        app.MapPost(ChatPath, async (HttpRequest request) =>
        {
            if (await stub.RecordAsync(request) is { } failure)
                return failure;
            return Results.Json(new
            {
                model = "stub",
                message = new { role = "assistant", content = stub.ChatContent },
                done = true,
                done_reason = "stop",
                prompt_eval_count = 812,
                eval_count = 31,
            });
        });
        app.MapPost(DecidePath, async (HttpRequest request) =>
            await stub.RecordAsync(request) ?? Results.Text(DecisionAnswers, "application/json"));

        await app.StartAsync();
        stub.Endpoint = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return stub;
    }

    public ValueTask DisposeAsync() => app.DisposeAsync();

    private async Task<IResult?> RecordAsync(HttpRequest request)
    {
        var body = await JsonSerializer.DeserializeAsync<JsonElement>(request.Body);
        requests.Enqueue(new StubRequest(request.Path, body));
        return StatusCode == StatusCodes.Status200OK ? null : Results.StatusCode(StatusCode);
    }
}
