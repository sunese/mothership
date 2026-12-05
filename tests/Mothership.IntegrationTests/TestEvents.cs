using Mothership.Contracts.Events;

namespace Mothership.IntegrationTests;

internal static class TestEvents
{
    /// <summary>A mail id no other test uses, in the collector's <c>&lt;account&gt;-&lt;uidValidity&gt;-&lt;uid&gt;</c> form.</summary>
    public static string NewMailId() => $"it{Guid.NewGuid():N}"[..12] + "-7-" + Random.Shared.Next(1, 100_000);

    /// <summary>A <see cref="MailCollected"/> whose body contains its mail id, so stub requests can be matched to it.</summary>
    public static MailCollected Collected(string mailId)
    {
        var now = DateTimeOffset.UtcNow;
        return new MailCollected(
            SchemaVersion: MailCollected.CurrentSchemaVersion,
            EventId: $"{mailId}.collected",
            MailId: mailId,
            AccountId: mailId.Split('-')[0],
            OccurredAt: now,
            RecordedAt: now,
            CorrelationId: mailId,
            CausationId: $"{mailId}.collected",
            UidValidity: 7,
            Uid: 42,
            Subject: "Dentist appointment",
            From: "reception@dentist.example",
            SentAt: now,
            Body: $"Your appointment is confirmed for Tuesday at 10:00. Reference {mailId}.",
            BodySanitizerVersion: 1,
            Attachments: new MailAttachments(0, []));
    }
}
