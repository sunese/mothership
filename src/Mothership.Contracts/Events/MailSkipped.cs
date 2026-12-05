namespace Mothership.Contracts.Events;

/// <summary>
/// A mail was found in the inbox but not downloaded. Its metadata comes from the IMAP
/// envelope; there is no body.
/// </summary>
/// <param name="SchemaVersion">Version of this event's shape. Changes are additive only.</param>
/// <param name="EventId">Deterministic id, <c>&lt;mailId&gt;.skipped</c>.</param>
/// <param name="MailId">Stable id of the mail, <c>&lt;accountId&gt;-&lt;uidValidity&gt;-&lt;uid&gt;</c>.</param>
/// <param name="AccountId">Configured label of the account the mail was found in.</param>
/// <param name="OccurredAt">When the collector found the mail.</param>
/// <param name="RecordedAt">When the event was produced.</param>
/// <param name="CorrelationId">Id shared by every event about this mail.</param>
/// <param name="CausationId">Id of the event that caused this one; this event's own id when nothing did.</param>
/// <param name="UidValidity">IMAP UIDVALIDITY of the mailbox.</param>
/// <param name="Uid">IMAP UID of the mail within <paramref name="UidValidity"/>.</param>
/// <param name="Reason">Why the mail was not downloaded.</param>
/// <param name="SizeBytes">Size reported by the server, or null if it reported none.</param>
/// <param name="MaxBytes">Largest size the collector downloads.</param>
/// <param name="Subject">Sanitized subject, or null if there is none.</param>
/// <param name="From">Sanitized address of the first From mailbox, IDN-encoded, without display name. Null if there is none.</param>
/// <param name="SentAt">Envelope date, or null if there is none.</param>
public sealed record MailSkipped(
    int SchemaVersion,
    string EventId,
    string MailId,
    string AccountId,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt,
    string CorrelationId,
    string CausationId,
    uint UidValidity,
    uint Uid,
    MailSkipReason Reason,
    long? SizeBytes,
    long MaxBytes,
    string? Subject,
    string? From,
    DateTimeOffset? SentAt) : IMailEvent
{
    public static string EventType => "MailSkipped";
    public const int CurrentSchemaVersion = 1;
}
