namespace Mothership.Contracts.Events;

/// <summary>
/// The summarizer began on a collected mail. <see cref="MailSummarized"/> or
/// <see cref="SummarizationFailed"/> follows, unless the summarizer stops before it is done.
/// </summary>
/// <param name="SchemaVersion">Version of this event's shape. Changes are additive only.</param>
/// <param name="EventId">Deterministic id, <c>&lt;mailId&gt;.summarization-started</c>.</param>
/// <param name="MailId">Id of the mail.</param>
/// <param name="AccountId">Configured label of the account the mail was read from.</param>
/// <param name="OccurredAt">When summarizing began.</param>
/// <param name="RecordedAt">When the event was produced.</param>
/// <param name="CorrelationId">Id shared by every event about this mail.</param>
/// <param name="CausationId">Id of the <see cref="MailCollected"/> event being summarized.</param>
/// <param name="Model">Ollama model used for the summary.</param>
/// <param name="DecisionModel">Ollama decision model used for the typed questions.</param>
/// <param name="PromptVersion">Version of the summary prompt and the decision questions.</param>
public sealed record SummarizationStarted(
    int SchemaVersion,
    string EventId,
    string MailId,
    string AccountId,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt,
    string CorrelationId,
    string CausationId,
    string Model,
    string DecisionModel,
    int PromptVersion) : IMailEvent
{
    public static string EventType => "SummarizationStarted";
    public const int CurrentSchemaVersion = 1;
}
