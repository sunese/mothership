using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Mothership.Summarizer.Configuration;
using Mothership.Summarizer.Summarization;
using Mothership.Summarizer.Telemetry;

namespace Mothership.Summarizer.Ollama;

/// <summary>The two Ollama calls the summarizer makes. Each throws <see cref="ModelUnavailableException"/> when Ollama cannot answer.</summary>
public interface IModelClient
{
    /// <summary>Asks the decision model the typed questions about <paramref name="state"/> and returns its answers by question name.</summary>
    Task<IReadOnlyDictionary<string, DecisionAnswer>> DecideAsync(
        string state, IReadOnlyDictionary<string, DecisionQuestion> questions, CancellationToken cancellationToken);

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
public sealed class OllamaClient(
    HttpClient http,
    IOptions<LlmOptions> options,
    SummarizerTelemetry telemetry,
    IOptions<TelemetryOptions> telemetryOptions) : IModelClient
{
    private bool CaptureContent => telemetryOptions.Value.CaptureModelContent;

    /// <summary>The JSON schema Ollama constrains the summary to. A schema is a JSON document, so it stays one.</summary>
    private static readonly JsonElement SummarySchema = JsonElement.Parse($$"""
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["summary"],
          "properties": { "summary": { "type": "string", "maxLength": {{SummaryRules.MaxLength}} } }
        }
        """);

    public async Task<IReadOnlyDictionary<string, DecisionAnswer>> DecideAsync(
        string state, IReadOnlyDictionary<string, DecisionQuestion> questions, CancellationToken cancellationToken)
    {
        var model = options.Value.DecisionModel;
        using var activity = SummarizerTelemetry.StartModelCall(SummarizerTelemetry.DecideOperation, model, http.BaseAddress);
        var started = Stopwatch.GetTimestamp();
        DecisionResponse? response = null;
        try
        {
            var request = new DecisionRequest(model, state, questions);
            response = await PostAsync<DecisionRequest, DecisionResponse>("v1/systemone", request, cancellationToken);
            var answers = response.Answers ?? throw new InvalidModelOutputException("The decision response has no answers.");
            telemetry.ModelCallFinished(activity, SummarizerTelemetry.DecideOperation, model, Stopwatch.GetElapsedTime(started),
                response.Usage?.InputTokens, response.Usage?.OutputTokens, finishReason: null, error: null);
            return answers;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            telemetry.ModelCallFinished(activity, SummarizerTelemetry.DecideOperation, model, Stopwatch.GetElapsedTime(started),
                response?.Usage?.InputTokens, response?.Usage?.OutputTokens, finishReason: null, e);
            throw;
        }
        finally
        {
            if (CaptureContent)
            {
                SummarizerTelemetry.SetContent(activity,
                    systemInstructions: JsonSerializer.Serialize(questions, OllamaJson.Options),
                    input: state,
                    output: response?.Answers is { } answers ? JsonSerializer.Serialize(answers, OllamaJson.Options) : null);
            }
        }
    }

    public async Task<string> SummarizeAsync(string instructions, string input, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        using var activity = SummarizerTelemetry.StartModelCall(SummarizerTelemetry.ChatOperation, settings.Model, http.BaseAddress);
        activity?.SetTag("gen_ai.request.temperature", 0.0);
        activity?.SetTag("gen_ai.request.max_tokens", settings.MaxOutputTokens);
        var started = Stopwatch.GetTimestamp();
        ChatResponse? response = null;
        try
        {
            var request = new ChatRequest(
                Model: settings.Model,
                Messages: [new ChatMessage("system", instructions), new ChatMessage("user", input)],
                Format: SummarySchema,
                Options: new ChatOptions(Temperature: 0, settings.ContextTokens, settings.MaxOutputTokens));
            response = await PostAsync<ChatRequest, ChatResponse>("api/chat", request, cancellationToken);
            if (response.DoneReason != "stop")
                throw new InvalidModelOutputException("The summary was cut off before the model finished.");
            var content = response.Message?.Content ?? throw new InvalidModelOutputException("The chat response has no message content.");
            telemetry.ModelCallFinished(activity, SummarizerTelemetry.ChatOperation, settings.Model, Stopwatch.GetElapsedTime(started),
                response.InputTokens, response.OutputTokens, response.DoneReason, error: null);
            return content;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            telemetry.ModelCallFinished(activity, SummarizerTelemetry.ChatOperation, settings.Model, Stopwatch.GetElapsedTime(started),
                response?.InputTokens, response?.OutputTokens, response?.DoneReason, e);
            throw;
        }
        finally
        {
            if (CaptureContent)
                SummarizerTelemetry.SetContent(activity, instructions, input, response?.Message?.Content);
        }
    }

    private async Task<TResponse> PostAsync<TRequest, TResponse>(string path, TRequest request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.PostAsJsonAsync(path, request, OllamaJson.Options, cancellationToken);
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
                return await response.Content.ReadFromJsonAsync<TResponse>(OllamaJson.Options, cancellationToken)
                    ?? throw new InvalidModelOutputException($"Ollama returned an empty body for {path}.");
            }
            catch (JsonException e)
            {
                throw new InvalidModelOutputException($"Ollama returned a body for {path} that does not match the expected shape.", e);
            }
        }
    }
}
