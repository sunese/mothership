using System.Text.Json;

namespace Mothership.Summarizer;

/// <summary>A model answered, but the answer broke a rule.</summary>
public sealed class InvalidModelOutputException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Reads and checks the LLM's summary answer. See "The summarizer's output fields" in <c>docs/decisions.md</c>.</summary>
public static class SummaryRules
{
    public const int MaxLength = 300;

    /// <summary>Returns the trimmed summary from <paramref name="json"/>, or throws <see cref="InvalidModelOutputException"/>.</summary>
    public static string Read(string json)
    {
        JsonElement root;
        try
        {
            root = JsonDocument.Parse(json).RootElement;
        }
        catch (JsonException e)
        {
            throw new InvalidModelOutputException("The summary answer is not valid JSON.", e);
        }

        if (root.ValueKind != JsonValueKind.Object
            || root.EnumerateObject().Count() != 1
            || !root.TryGetProperty("summary", out var summaryElement)
            || summaryElement.ValueKind != JsonValueKind.String)
        {
            throw new InvalidModelOutputException("The summary answer must be an object with exactly one string field, summary.");
        }

        var summary = summaryElement.GetString()!.Trim();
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
