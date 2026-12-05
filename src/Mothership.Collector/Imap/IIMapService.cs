using Mothership.Collector.Checkpoints;

namespace Mothership.Collector.Imap;

public interface IIMapService
{
    /// <summary>
    /// Returns the inbox's mails after <paramref name="checkpoint"/>, in UID order: an
    /// <see cref="Email"/> for each downloaded mail and a <see cref="SkippedEmail"/> for each
    /// mail that was not. Without a checkpoint, or when its UIDVALIDITY no longer matches,
    /// returns the unread mails instead.
    /// </summary>
    IAsyncEnumerable<FetchedMail> FetchNewEmailsAsync(CollectorCheckpoint? checkpoint, CancellationToken cancellationToken);
}
