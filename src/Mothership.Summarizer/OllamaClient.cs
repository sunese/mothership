using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace Mothership.Summarizer;

/// <summary>The two Ollama calls the summarizer makes. Each throws <see cref="ModelUnavailableException"/> when Ollama cannot answer.</summary>
public interface IModelClient
{
    /// <summary>Asks the decision model the typed questions about <paramref name="state"/> and returns the raw <c>answers</c> object.</summary>
    Task<JsonObject> DecideAsync(string state, JsonObject questions, CancellationToken cancellationToken);

    /// <summary>Asks the LLM for a summary and returns the raw JSON text of its answer.</summary>
    Task<string> SummarizeAsync(string instructions, string input, CancellationToken cancellationToken);
}

/// <summary>Ollama could not be reached, timed out or returned an error status.</summary>
public sealed class ModelUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Calls Ollama over HTTP. The <see cref="HttpClient"/> must use <see cref="LocalNetwork.ConnectAsync"/>.
/// </summary>
/// <remarks>
/// Chat with a JSON schema in <c>format</c> and <c>think: false</c>: https://docs.ollama.com/capabilities/structured-outputs,
/// https://docs.ollama.com/capabilities/thinking. Decision models on <c>/v1/systemone</c>: https://ollama.com/library/strands-decider.
/// </remarks>
public sealed class OllamaClient(HttpClient http, IOptions<LlmOptions> options) : IModelClient
{
    private static readonly JsonObject SummarySchema = new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray("summary"),
        ["properties"] = new JsonObject
        {
            ["summary"] = new JsonObject { ["type"] = "string", ["maxLength"] = SummaryRules.MaxLength },
        },
    };

    public async Task<JsonObject> DecideAsync(string state, JsonObject questions, CancellationToken cancellationToken)
    {
        var request = new JsonObject
        {
            ["model"] = options.Value.DecisionModel,
            ["state"] = state,
            ["questions"] = questions.DeepClone(),
        };
        var response = await PostAsync("v1/systemone", request, cancellationToken);
        return response["answers"] as JsonObject
            ?? throw new InvalidModelOutputException("The decision response has no answers object.");
    }

    public async Task<string> SummarizeAsync(string instructions, string input, CancellationToken cancellationToken)
    {
        var request = new JsonObject
        {
            ["model"] = options.Value.Model,
            ["stream"] = false,
            ["think"] = false,
            ["format"] = SummarySchema.DeepClone(),
            ["options"] = new JsonObject
            {
                ["temperature"] = 0,
                ["num_ctx"] = options.Value.ContextTokens,
                ["num_predict"] = options.Value.MaxOutputTokens,
            },
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = instructions },
                new JsonObject { ["role"] = "user", ["content"] = input }),
        };
        var response = await PostAsync("api/chat", request, cancellationToken);
        if (response["done_reason"]?.GetValue<string>() is not "stop")
            throw new InvalidModelOutputException("The summary was cut off before the model finished.");
        return response["message"]?["content"]?.GetValue<string>()
            ?? throw new InvalidModelOutputException("The chat response has no message content.");
    }

    private async Task<JsonObject> PostAsync(string path, JsonObject request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.PostAsJsonAsync(path, request, cancellationToken);
        }
        catch (HttpRequestException e)
        {
            throw new ModelUnavailableException($"Ollama could not be reached at {path}.", e);
        }
        catch (TaskCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ModelUnavailableException($"Ollama did not answer {path} in time.", e);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new ModelUnavailableException($"Ollama answered {path} with status {(int)response.StatusCode}.");

            try
            {
                return await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken)
                    ?? throw new InvalidModelOutputException($"Ollama returned an empty body for {path}.");
            }
            catch (JsonException e)
            {
                throw new InvalidModelOutputException($"Ollama returned invalid JSON for {path}.", e);
            }
        }
    }
}
