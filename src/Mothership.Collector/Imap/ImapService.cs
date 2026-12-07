using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using Mothership.Collector.Checkpoints;
using Mothership.Collector.Configuration;
using Mothership.Collector.Sanitization;
using Mothership.Contracts.Events;

namespace Mothership.Collector.Imap;

public class ImapService(IOptions<ImapOptions> options, ILogger<ImapService> logger) : IIMapService
{
    private readonly ImapOptions imapSettings = options.Value;

    public async IAsyncEnumerable<FetchedMail> FetchNewEmailsAsync(CollectorCheckpoint? checkpoint, [EnumeratorCancellation] CancellationToken ct)
    {
        using var client = new ImapClient();
        var socketOptions = SecureSocketOptions.None; // Plain IMAP; ImapSettingsValidator allows this only in Development.
        if (imapSettings.UseTls)
        {
            socketOptions = SecureSocketOptions.StartTls;
            client.ServerCertificateValidationCallback = (_, certificate, _, _) => MatchesPinnedFingerprint(certificate);
        }
        await client.ConnectAsync(imapSettings.Host, imapSettings.Port, socketOptions, ct);
        await client.AuthenticateAsync(imapSettings.Username, imapSettings.Password, ct);
        await client.Inbox.OpenAsync(MailKit.FolderAccess.ReadOnly, ct);
        var uidValidity = client.Inbox.UidValidity;
        IList<UniqueId> uids;
        if (checkpoint is not null && checkpoint.UidValidity == uidValidity)
        {
            var newer = SearchQuery.Uids(new UniqueIdRange(uidValidity, checkpoint.LastUid + 1, uint.MaxValue));
            var found = await client.Inbox.SearchAsync(Since(newer, imapSettings.Since), ct);
            uids = After(found, checkpoint.LastUid);
        }
        else
        {
            if (checkpoint is not null)
            {
                logger.LogWarning(
                    "UIDVALIDITY changed from {Old} to {New}. Collecting unread mails again; they get new mail ids.",
                    checkpoint.UidValidity, uidValidity);
            }
            uids = await client.Inbox.SearchAsync(Since(SearchQuery.NotSeen, imapSettings.Since), ct);
        }

        if (uids.Count == 0)
            yield break;

        var summaries = await client.Inbox.FetchAsync(
            uids, MessageSummaryItems.UniqueId | MessageSummaryItems.Size | MessageSummaryItems.Envelope, ct);
        foreach (var summary in summaries.OrderBy(s => s.UniqueId))
        {
            var uid = summary.UniqueId;

            // Fail closed: an unknown size is treated like a size over the limit.
            MailSkipReason? skipReason =
                summary.Size is not { } size ? MailSkipReason.SizeUnknown
                : size > imapSettings.MaxMessageBytes ? MailSkipReason.TooLarge
                : null;
            if (skipReason is { } reason)
            {
                logger.LogWarning(
                    "Not downloading message {Uid}: {Reason}, size {Size} bytes, limit {MaxMessageBytes} bytes.",
                    uid.Id, reason, summary.Size, imapSettings.MaxMessageBytes);
                yield return new SkippedEmail(
                    Uid: uid.Id,
                    UidValidity: uidValidity,
                    Reason: reason,
                    SizeBytes: summary.Size,
                    Subject: HeaderReader.Subject(summary.Envelope?.Subject),
                    From: summary.Envelope is { } envelope ? HeaderReader.SenderAddress(envelope.From) : null,
                    Date: summary.Envelope?.Date);
                continue;
            }

            using var stream = await client.Inbox.GetStreamAsync(uid, ct);
            var message = await MimeMessage.LoadAsync(stream, ct);
            var attachments = await AttachmentReader.ReadAsync(message, ct);
            yield return new Email(
                Uid: uid.Id,
                UidValidity: uidValidity,
                Subject: HeaderReader.Subject(message.Subject),
                Body: BodySanitizer.Sanitize(message.TextBody, message.HtmlBody),
                From: HeaderReader.SenderAddress(message.From),
                Date: message.Date,
                Attachments: attachments);
        }
    }

    /// <summary>
    /// Narrows <paramref name="query"/> to mails whose internal date is on or after
    /// <paramref name="since"/> (IMAP <c>SINCE</c>, RFC 9051, section 6.4.4).
    /// </summary>
    internal static SearchQuery Since(SearchQuery query, DateOnly? since) =>
        since is { } date ? query.And(SearchQuery.DeliveredAfter(date.ToDateTime(TimeOnly.MinValue))) : query;

    /// <summary>
    /// Keeps the UIDs above <paramref name="lastUid"/>. A search for <c>n:*</c> always matches the
    /// highest UID in the mailbox, even when it is below <c>n</c> (RFC 9051, section 6.4.9).
    /// </summary>
    internal static IList<UniqueId> After(IEnumerable<UniqueId> uids, uint lastUid) =>
        [.. uids.Where(u => u.Id > lastUid)];

    private bool MatchesPinnedFingerprint(System.Security.Cryptography.X509Certificates.X509Certificate? certificate) =>
        certificate is not null
        && string.Equals(
            certificate.GetCertHashString(HashAlgorithmName.SHA256),
            imapSettings.CertificateFingerprint,
            StringComparison.OrdinalIgnoreCase);
}
