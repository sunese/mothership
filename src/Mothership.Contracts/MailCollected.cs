namespace Mothership.Contracts;

/// <summary>
/// A mail was read from the inbox and its sanitized body was stored in the blob store.
/// </summary>
/// <param name="SchemaVersion">Version of this event's shape. Changes are additive only.</param>
/// <param name="EventId">Deterministic id, <c>&lt;mailId&gt;.collected</c>.</param>
/// <param name="MailId">Stable id of the mail, <c>&lt;accountId&gt;-&lt;uidValidity&gt;-&lt;uid&gt;</c>.</param>
/// <param name="AccountId">Configured label of the account the mail was read from.</param>
/// <param name="OccurredAt">When the collector read the mail.</param>
/// <param name="RecordedAt">When the event was produced.</param>
/// <param name="CorrelationId">Id shared by every event about this mail.</param>
/// <param name="CausationId">Id of the event that caused this one; this event's own id when nothing did.</param>
/// <param name="UidValidity">IMAP UIDVALIDITY of the mailbox when the mail was read.</param>
/// <param name="Uid">IMAP UID of the mail within <paramref name="UidValidity"/>.</param>
/// <param name="Subject">Sanitized subject, or null if there is none.</param>
/// <param name="From">Sanitized address of the first From mailbox, IDN-encoded, without display name. Null if there is none.</param>
/// <param name="SentAt">Date header.</param>
/// <param name="BodyBlobId">Blob store id of the sanitized body, <c>sha256:&lt;hex&gt;</c>.</param>
/// <param name="BodySanitizerVersion">Version of the sanitizer that produced the body.</param>
/// <param name="Attachments">Attachment metadata.</param>
public sealed record MailCollected(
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
    string? Subject,
    string? From,
    DateTimeOffset SentAt,
    string BodyBlobId,
    int BodySanitizerVersion,
    MailAttachments Attachments) : IMailEvent
{
    public static string EventType => "MailCollected";
    public const int CurrentSchemaVersion = 1;
}

/// <param name="Count">Number of attachments, including those not listed in <paramref name="Items"/>.</param>
/// <param name="Items">The first attachments.</param>
public sealed record MailAttachments(int Count, IReadOnlyList<MailAttachment> Items);

/// <param name="FileName">Sanitized file name, or null if there is none.</param>
/// <param name="ContentType">Declared content type, or <c>unknown</c>.</param>
/// <param name="SizeBytes">Decoded size, or null when not measured.</param>
public sealed record MailAttachment(string? FileName, string ContentType, long? SizeBytes);
