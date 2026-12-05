using Mothership.Contracts.Events;

namespace Mothership.Collector.Imap;

/// <summary>A mail found in the inbox, identified by its UID.</summary>
public abstract record FetchedMail(uint Uid, uint UidValidity);

/// <summary>A downloaded mail. Subject and From are sanitized by <see cref="HeaderReader"/>.</summary>
public sealed record Email(
    uint Uid,
    uint UidValidity,
    string? Subject,
    string Body,
    string? From,
    DateTimeOffset Date,
    Attachments Attachments) : FetchedMail(Uid, UidValidity);

/// <summary>A mail that was not downloaded. Metadata comes from the IMAP envelope.</summary>
public sealed record SkippedEmail(
    uint Uid,
    uint UidValidity,
    MailSkipReason Reason,
    long? SizeBytes,
    string? Subject,
    string? From,
    DateTimeOffset? Date) : FetchedMail(Uid, UidValidity);
