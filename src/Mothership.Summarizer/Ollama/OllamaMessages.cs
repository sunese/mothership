using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mothership.Summarizer.Ollama;

/// <summary>Request and response shapes of the two Ollama endpoints the summarizer calls.</summary>
/// <remarks>
/// <c>/api/chat</c>: https://docs.ollama.com/capabilities/structured-outputs.
/// <c>/v1/systemone</c>: https://ollama.com/library/strands-decider.
/// </remarks>
public static class OllamaJson
{
    /// <summary>camelCase names; unlike the web defaults, numbers are not read from strings.</summary>
    public static JsonSerializerOptions Options { get; } = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
}

public sealed record ChatRequest(
    string Model,
    IReadOnlyList<ChatMessage> Messages,
    JsonElement Format,
    ChatOptions Options,
    bool Stream = false,
    bool Think = false);

public sealed record ChatMessage(string Role, string Content);

public sealed record ChatOptions(
    double Temperature,
    [property: JsonPropertyName("num_ctx")] int ContextTokens,
    [property: JsonPropertyName("num_predict")] int MaxOutputTokens);

public sealed record ChatResponse(
    ChatMessage? Message,
    [property: JsonPropertyName("done_reason")] string? DoneReason,
    [property: JsonPropertyName("prompt_eval_count")] long? InputTokens = null,
    [property: JsonPropertyName("eval_count")] long? OutputTokens = null);

public sealed record DecisionRequest(
    string Model,
    string State,
    IReadOnlyDictionary<string, DecisionQuestion> Questions);

/// <param name="Type"><c>choice</c>, <c>score</c> or <c>noul</c>.</param>
/// <param name="Instructions">The question.</param>
/// <param name="Criteria">An object of option names to descriptions for <c>choice</c> and <c>noul</c>; a list of ascending levels for <c>score</c>.</param>
public sealed record DecisionQuestion(string Type, string Instructions, JsonElement Criteria);

public sealed record DecisionResponse(IReadOnlyDictionary<string, DecisionAnswer>? Answers, DecisionUsage? Usage = null);

public sealed record DecisionUsage(
    [property: JsonPropertyName("input_tokens")] long? InputTokens,
    [property: JsonPropertyName("output_tokens")] long? OutputTokens);

/// <summary>One answer. Which fields are set depends on <see cref="Type"/>.</summary>
/// <param name="Choice">The chosen option, for <c>choice</c>.</param>
/// <param name="Score">Expected position on the scale, for <c>score</c>.</param>
/// <param name="Noul">Probability of yes, for <c>noul</c>.</param>
/// <param name="Probabilities">Probability per option or level, for <c>choice</c> and <c>score</c>.</param>
public sealed record DecisionAnswer(
    string? Type,
    string? Choice,
    double? Score,
    double? Noul,
    IReadOnlyDictionary<string, double>? Probabilities);

/// <summary>The LLM's answer. Any other field makes it invalid.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SummaryAnswer
{
    public required string Summary { get; init; }
}
