namespace Mothership.Collector.Imap;

/// <summary>
/// What the collector reports about one attachment.
/// </summary>
/// <param name="FileName">Sender-supplied name after <see cref="TextSanitizer"/>, or null if there is none.
/// Still untrusted: escape it when rendering, and neutralize it like the body before it goes into a prompt.</param>
/// <param name="ContentType">Sender-declared type, lowercased, if it has the shape <c>type/subtype</c>;
/// otherwise <c>unknown</c>. A label, not a fact about the content.</param>
/// <param name="SizeBytes">Decoded size, measured by the collector. Null when it is not measured
/// (an attached message rather than a file).</param>
public sealed record AttachmentInfo(string? FileName, string ContentType, long? SizeBytes);

/// <param name="Count">How many attachments the mail has, including those left out of <paramref name="Items"/>.</param>
/// <param name="Items">The first attachments, at most <see cref="AttachmentReader.MaxListed"/>.</param>
public sealed record Attachments(int Count, IReadOnlyList<AttachmentInfo> Items)
{
    public static Attachments None { get; } = new(0, []);
}
