using MimeKit;
using Mothership.Collector.Sanitization;

namespace Mothership.Collector.Imap;

/// <summary>Extracts the subject and sender address from a mail's headers.</summary>
public static class HeaderReader
{
    public const int MaxSubjectLength = 500;

    /// <summary>Longest valid address (RFC 5321 path limit minus the angle brackets).</summary>
    public const int MaxAddressLength = 254;

    /// <summary>The subject after <see cref="TextSanitizer"/>, or null if it is missing or empty.</summary>
    public static string? Subject(string? subject) =>
        subject is null ? null : NullIfEmpty(TextSanitizer.StripUnsafeCharacters(subject, MaxSubjectLength));

    /// <summary>
    /// The address of the first mailbox in <paramref name="from"/>, IDN-encoded (punycode) and
    /// without display name, after <see cref="TextSanitizer"/>. Null if there is no mailbox
    /// or the address cannot be encoded.
    /// </summary>
    /// <remarks>MimeKit.Core 5.0.0 <c>MailboxAddress.GetAddress(bool)</c>, checked with dotnet-inspect.</remarks>
    public static string? SenderAddress(InternetAddressList from)
    {
        var mailbox = from.Mailboxes.FirstOrDefault();
        if (mailbox is null)
            return null;

        string address;
        try
        {
            address = mailbox.GetAddress(idnEncode: true);
        }
        catch (ArgumentException)
        {
            return null;
        }

        return NullIfEmpty(TextSanitizer.StripUnsafeCharacters(address, MaxAddressLength));
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;
}
