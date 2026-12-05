using System.Text.RegularExpressions;
using MimeKit;
using MimeKit.IO;
using Mothership.Collector.Sanitization;

namespace Mothership.Collector.Imap;

/// <summary>
/// Lists a mail's attachments as metadata only: name, declared type and size. Attachment
/// content is never kept or passed on.
/// </summary>
/// <remarks>
/// Checked against MimeKit.Core 5.0.0 with dotnet-inspect: <see cref="MimeMessage.Attachments"/>
/// returns only parts whose Content-Disposition is "attachment", so inline images (logos in
/// HTML mail) are not counted. A file sent without that header is not counted either.
/// </remarks>
public static partial class AttachmentReader
{
    public const int MaxListed = 20;
    public const int MaxFileNameLength = 100;
    public const string UnknownContentType = "unknown";

    public static async Task<Attachments> ReadAsync(MimeMessage message, CancellationToken ct)
    {
        var count = 0;
        var items = new List<AttachmentInfo>();

        foreach (var entity in message.Attachments)
        {
            count++;
            if (items.Count < MaxListed)
                items.Add(await DescribeAsync(entity, ct));
        }

        return count == 0 ? Attachments.None : new Attachments(count, items);
    }

    private static async Task<AttachmentInfo> DescribeAsync(MimeEntity entity, CancellationToken ct)
    {
        var rawName = entity is MimePart part ? part.FileName : entity.ContentDisposition?.FileName;
        var size = entity is MimePart { Content: { } content } ? await MeasureDecodedAsync(content, ct) : (long?)null;

        return new AttachmentInfo(
            FileName: SanitizeFileName(rawName),
            ContentType: NormalizeContentType(entity.ContentType.MimeType),
            SizeBytes: size);
    }

    internal static string? SanitizeFileName(string? name)
    {
        if (name is null)
            return null;

        var clean = TextSanitizer.StripUnsafeCharacters(name, MaxFileNameLength).Trim();
        return clean.Length == 0 ? null : clean;
    }

    internal static string NormalizeContentType(string? mimeType)
    {
        if (mimeType is null)
            return UnknownContentType;

        var lowered = mimeType.ToLowerInvariant();
        return MimeTypeShape().IsMatch(lowered) ? lowered : UnknownContentType;
    }

    private static async Task<long> MeasureDecodedAsync(IMimeContent content, CancellationToken ct)
    {
        using var measuring = new MeasuringStream();
        await content.DecodeToAsync(measuring, ct);
        return measuring.Length;
    }

    // type/subtype with the restricted-name characters of RFC 6838 section 4.2, 1 to 64 each.
    // \z, not $: in .NET, $ also matches before a trailing newline.
    [GeneratedRegex(@"^[a-z0-9][a-z0-9!#$&^_.+-]{0,63}/[a-z0-9][a-z0-9!#$&^_.+-]{0,63}\z")]
    private static partial Regex MimeTypeShape();
}
