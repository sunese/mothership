namespace Mothership.Summarizer.Configuration;

/// <summary>Ollama settings, bound from the <c>Llm</c> section (for example <c>Llm__Endpoint</c>).</summary>
public sealed class LlmOptions
{
    /// <summary>Base URL of Ollama on the local network, for example <c>http://localhost:11434</c>.</summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>Model that writes the summary, for example <c>qwen3.5:9b</c>.</summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>Decision model that answers the typed questions, for example <c>pplx-decider-flash</c>.</summary>
    public string DecisionModel { get; set; } = string.Empty;

    /// <summary>Context window for the summary call, in tokens. Large enough for a 20,000-character body.</summary>
    public int ContextTokens { get; set; } = 12_288;

    /// <summary>Most tokens the summary call may generate.</summary>
    public int MaxOutputTokens { get; set; } = 200;

    /// <summary>Timeout of one call. The first call after Ollama starts also loads the model.</summary>
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>Attempts per mail before <c>SummarizationFailed</c>: one plus at most two retries.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>Wait between attempts.</summary>
    public int RetryDelaySeconds { get; set; } = 2;
}
