using System.Text.Json;
using Mothership.Summarizer.Ollama;

namespace Mothership.Summarizer.Summarization;

/// <summary>A model answered, but the answer broke a rule.</summary>
public sealed class InvalidModelOutputException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Reads and checks the LLM's summary answer. See "The summarizer's output fields" in <c>docs/decisions.md</c>.</summary>
public static class SummaryRules
{
    public const int MaxLength = 300;

    /// <summary>Returns the trimmed summary from <paramref name="json"/>, or throws <see cref="InvalidModelOutputException"/>.</summary>
    public static string Read(string json)
    {
        SummaryAnswer? answer;
        try
        {
            answer = JsonSerializer.Deserialize<SummaryAnswer>(json, OllamaJson.Options);
        }
        catch (JsonException e)
        {
            throw new InvalidModelOutputException("The summary answer must be an object with exactly one string field, summary.", e);
        }

        var summary = answer?.Summary?.Trim() ?? "";
        if (summary.Length is 0 or > MaxLength)
            throw new InvalidModelOutputException($"The summary must be 1 to {MaxLength} characters.");
        if (summary.Contains("://", StringComparison.Ordinal) || summary.Contains("www.", StringComparison.OrdinalIgnoreCase))
            throw new InvalidModelOutputException("The summary contains a URL.");
        if (summary.IndexOfAny(['<', '>']) >= 0)
            throw new InvalidModelOutputException("The summary contains markup.");
        if (summary.Any(char.IsControl))
            throw new InvalidModelOutputException("The summary contains control characters.");

        return summary;
    }
}
