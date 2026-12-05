using System.Text.Json.Serialization;

namespace Mothership.Contracts.Events;

/// <summary>
/// A collected mail could not be summarized within the bounded number of attempts.
/// </summary>
/// <param name="SchemaVersion">Version of this event's shape. Changes are additive only.</param>
/// <param name="EventId">Deterministic id, <c>&lt;mailId&gt;.summarization-failed</c>.</param>
/// <param name="MailId">Id of the mail.</param>
/// <param name="AccountId">Configured label of the account the mail was read from.</param>
/// <param name="OccurredAt">When the last attempt failed.</param>
/// <param name="RecordedAt">When the event was produced.</param>
/// <param name="CorrelationId">Id shared by every event about this mail.</param>
/// <param name="CausationId">Id of the <see cref="MailCollected"/> event that could not be summarized.</param>
/// <param name="Reason">Why the last attempt failed.</param>
/// <param name="Attempts">Number of attempts made.</param>
/// <param name="Model">Ollama model used for the summary.</param>
/// <param name="DecisionModel">Ollama decision model used for the typed questions.</param>
/// <param name="PromptVersion">Version of the summary prompt and the decision questions.</param>
public sealed record SummarizationFailed(
    int SchemaVersion,
    string EventId,
    string MailId,
    string AccountId,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt,
    string CorrelationId,
    string CausationId,
    SummarizationFailureReason Reason,
    int Attempts,
    string Model,
    string DecisionModel,
    int PromptVersion) : IMailEvent
{
    public static string EventType => "SummarizationFailed";
    public const int CurrentSchemaVersion = 1;
}

/// <summary>Why summarizing failed. Serialized as its name, for example <c>"InvalidOutput"</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SummarizationFailureReason>))]
public enum SummarizationFailureReason
{
    /// <summary>Ollama could not be reached, timed out or returned an error status.</summary>
    ModelUnavailable,

    /// <summary>A model answered, but the answer did not pass validation.</summary>
    InvalidOutput,
}
