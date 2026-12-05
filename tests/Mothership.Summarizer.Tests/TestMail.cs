using Mothership.Contracts.Events;
using Mothership.Summarizer.Ollama;

namespace Mothership.Summarizer.Tests;

internal static class TestMail
{
    public static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    public static MailCollected Collected(
        string? subject = "Invoice",
        string? from = "sender@example.com",
        string body = "Please pay 42 EUR by Friday.",
        MailAttachments? attachments = null) => new(
        SchemaVersion: 1,
        EventId: "proton-7-42.collected",
        MailId: "proton-7-42",
        AccountId: "proton",
        OccurredAt: Now,
        RecordedAt: Now,
        CorrelationId: "proton-7-42",
        CausationId: "proton-7-42.collected",
        UidValidity: 7,
        Uid: 42,
        Subject: subject,
        From: from,
        SentAt: Now,
        Body: body,
        BodySanitizerVersion: 1,
        Attachments: attachments ?? new MailAttachments(0, []));

    public static Dictionary<string, DecisionAnswer> Answers(string json = DentistAnswers) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, DecisionAnswer>>(json, OllamaJson.Options)!;

    /// <summary>Decision answers in the shape pplx-decider-flash returned for the dentist fixture.</summary>
    public const string DentistAnswers = """
        {
          "category": {"type": "choice", "choice": "health", "probabilities": {"personal": 0.005, "health": 0.964, "notification": 0.023}, "confidence": 0.96},
          "urgency": {"type": "score", "score": 1.10, "probabilities": {"0": 0.16, "1": 0.57, "2": 0.27}, "confidence": 0.36},
          "action_needed": {"type": "noul", "noul": 0.77},
          "phishing": {"type": "noul", "noul": 0.019},
          "ai_instructions": {"type": "noul", "noul": 0.0009}
        }
        """;
}
