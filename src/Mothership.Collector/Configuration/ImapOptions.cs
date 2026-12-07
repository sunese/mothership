namespace Mothership.Collector.Configuration;

public class ImapOptions
{
    /// <summary>
    /// Short label for the account: 1 to 32 lowercase ASCII letters and digits. Part of every
    /// mail id and the checkpoint key, so changing it re-collects the inbox under new ids.
    /// </summary>
    public required string AccountId { get; set; }

    public required string Host { get; set; }
    public required int Port { get; set; }
    public required string Username { get; set; }
    public required string Password { get; set; }
    public required int PollingIntervalSeconds { get; set; }

    /// <summary>
    /// Use STARTTLS with a pinned certificate. Defaults to true. Setting it to false
    /// (plain IMAP, for GreenMail) is only allowed in Development.
    /// </summary>
    public bool UseTls { get; set; } = true;

    /// <summary>
    /// SHA-256 fingerprint of the IMAP server's certificate as 64 hex characters, no separators.
    /// Required whenever <see cref="UseTls"/> is true.
    /// </summary>
    public string? CertificateFingerprint { get; set; }

    /// <summary>
    /// Largest message, in bytes as reported by the server (RFC822.SIZE), that is downloaded.
    /// Larger messages, and messages whose size the server does not report, are not downloaded.
    /// Defaults to 25 MiB.
    /// </summary>
    public long MaxMessageBytes { get; set; } = 25 * 1024 * 1024;

    /// <summary>
    /// Mails the server received before this date (yyyy-MM-dd) are not collected.
    /// Unset means no date limit.
    /// </summary>
    public DateOnly? Since { get; set; }
}
