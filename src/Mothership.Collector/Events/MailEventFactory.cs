using Mothership.Collector.Imap;
using Mothership.Collector.Sanitization;
using Mothership.Contracts.Events;

namespace Mothership.Collector.Events;

public static class MailEventFactory
{
    /// <summary>
    /// Mail id: <c>&lt;accountId&gt;-&lt;uidValidity&gt;-&lt;uid&gt;</c>. Unique per account for as
    /// long as the inbox's UIDVALIDITY does not change.
    /// </summary>
    public static string MailId(string accountId, uint uidValidity, uint uid) => $"{accountId}-{uidValidity}-{uid}";

    public static MailCollected Collected(
        string accountId, Email email, DateTimeOffset occurredAt, DateTimeOffset recordedAt)
    {
        var mailId = MailId(accountId, email.UidValidity, email.Uid);
        var eventId = $"{mailId}.collected";

        return new MailCollected(
            SchemaVersion: MailCollected.CurrentSchemaVersion,
            EventId: eventId,
            MailId: mailId,
            AccountId: accountId,
            OccurredAt: occurredAt,
            RecordedAt: recordedAt,
            CorrelationId: mailId,
            CausationId: eventId,
            UidValidity: email.UidValidity,
            Uid: email.Uid,
            Subject: email.Subject,
            From: email.From,
            SentAt: email.Date,
            Body: email.Body,
            BodySanitizerVersion: BodySanitizer.Version,
            Attachments: new MailAttachments(
                email.Attachments.Count,
                [.. email.Attachments.Items.Select(a => new MailAttachment(a.FileName, a.ContentType, a.SizeBytes))]));
    }

    public static MailSkipped Skipped(
        string accountId, SkippedEmail email, long maxBytes, DateTimeOffset occurredAt, DateTimeOffset recordedAt)
    {
        var mailId = MailId(accountId, email.UidValidity, email.Uid);
        var eventId = $"{mailId}.skipped";

        return new MailSkipped(
            SchemaVersion: MailSkipped.CurrentSchemaVersion,
            EventId: eventId,
            MailId: mailId,
            AccountId: accountId,
            OccurredAt: occurredAt,
            RecordedAt: recordedAt,
            CorrelationId: mailId,
            CausationId: eventId,
            UidValidity: email.UidValidity,
            Uid: email.Uid,
            Reason: email.Reason,
            SizeBytes: email.SizeBytes,
            MaxBytes: maxBytes,
            Subject: email.Subject,
            From: email.From,
            SentAt: email.Date);
    }
}
