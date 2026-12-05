using System.Text.Json.Serialization;

namespace Mothership.Contracts.Events;

/// <summary>
/// A collected mail was summarized and classified by local models.
/// </summary>
/// <param name="SchemaVersion">Version of this event's shape. Changes are additive only.</param>
/// <param name="EventId">Deterministic id, <c>&lt;mailId&gt;.summarized</c>.</param>
/// <param name="MailId">Id of the summarized mail.</param>
/// <param name="AccountId">Configured label of the account the mail was read from.</param>
/// <param name="OccurredAt">When the summary was made.</param>
/// <param name="RecordedAt">When the event was produced.</param>
/// <param name="CorrelationId">Id shared by every event about this mail.</param>
/// <param name="CausationId">Id of the <see cref="MailCollected"/> event that was summarized.</param>
/// <param name="Summary">Plain text from the LLM, at most 300 characters, without URLs or markup. Untrusted: escape it when rendering.</param>
/// <param name="Category">Most likely category according to the decision model.</param>
/// <param name="Urgency">Urgency derived from <see cref="MailDecisionScores.UrgencyScore"/>.</param>
/// <param name="ActionNeeded">Whether the owner is asked to do something.</param>
/// <param name="Phishing">Whether the mail is likely phishing or a scam.</param>
/// <param name="AiInstructions">Whether the mail contains instructions aimed at an AI system.</param>
/// <param name="Scores">The decision model's probabilities the fields above were derived from.</param>
/// <param name="Model">Ollama model that wrote <paramref name="Summary"/>.</param>
/// <param name="DecisionModel">Ollama decision model that answered the typed questions.</param>
/// <param name="PromptVersion">Version of the summary prompt and the decision questions.</param>
public sealed record MailSummarized(
    int SchemaVersion,
    string EventId,
    string MailId,
    string AccountId,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt,
    string CorrelationId,
    string CausationId,
    string Summary,
    MailCategory Category,
    MailUrgency Urgency,
    bool ActionNeeded,
    bool Phishing,
    bool AiInstructions,
    MailDecisionScores Scores,
    string Model,
    string DecisionModel,
    int PromptVersion) : IMailEvent
{
    public static string EventType => "MailSummarized";
    public const int CurrentSchemaVersion = 1;
}

/// <param name="Category">Probability of the chosen category.</param>
/// <param name="UrgencyScore">Expected position on the urgency scale, from 0 (low) to 2 (high).</param>
/// <param name="ActionNeeded">Probability that an action is needed.</param>
/// <param name="Phishing">Probability of phishing or a scam.</param>
/// <param name="AiInstructions">Probability of instructions aimed at an AI system.</param>
public sealed record MailDecisionScores(
    double Category,
    double UrgencyScore,
    double ActionNeeded,
    double Phishing,
    double AiInstructions);

/// <summary>Category of a mail. Serialized in lower case, for example <c>"finance"</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MailCategory>))]
public enum MailCategory
{
    [JsonStringEnumMemberName("personal")] Personal,
    [JsonStringEnumMemberName("work")] Work,
    [JsonStringEnumMemberName("finance")] Finance,
    [JsonStringEnumMemberName("health")] Health,
    [JsonStringEnumMemberName("shopping")] Shopping,
    [JsonStringEnumMemberName("travel")] Travel,
    [JsonStringEnumMemberName("newsletter")] Newsletter,
    [JsonStringEnumMemberName("notification")] Notification,
    [JsonStringEnumMemberName("other")] Other,
}

/// <summary>Urgency of a mail. Serialized in lower case, for example <c>"high"</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MailUrgency>))]
public enum MailUrgency
{
    /// <summary>Informational, no deadline.</summary>
    [JsonStringEnumMemberName("low")] Low,

    /// <summary>Handle in the coming days.</summary>
    [JsonStringEnumMemberName("normal")] Normal,

    /// <summary>Needs attention within about a day, or has a deadline within two days.</summary>
    [JsonStringEnumMemberName("high")] High,
}
