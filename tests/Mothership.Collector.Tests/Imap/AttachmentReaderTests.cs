using System.Text;
using MimeKit;
using Mothership.Collector.Imap;

namespace Mothership.Collector.Tests.Imap;

public class AttachmentReaderTests
{
    // "hello world", 11 bytes once decoded.
    private const string HelloWorldBase64 = "aGVsbG8gd29ybGQ=";

    [Fact]
    public async Task Mail_without_attachments_has_none()
    {
        var message = Parse(Mail(TextPart()));

        var result = await AttachmentReader.ReadAsync(message, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.Count);
        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task Reads_name_type_and_decoded_size()
    {
        var message = Parse(Mail(TextPart(), FilePart("attachment; filename=\"faktura.pdf\"", "application/pdf")));

        var result = await AttachmentReader.ReadAsync(message, TestContext.Current.CancellationToken);

        Assert.Equal(1, result.Count);
        var item = Assert.Single(result.Items);
        Assert.Equal("faktura.pdf", item.FileName);
        Assert.Equal("application/pdf", item.ContentType);
        Assert.Equal(11, item.SizeBytes);
    }

    [Fact]
    public async Task Inline_parts_are_not_attachments()
    {
        var message = Parse(Mail(TextPart(), FilePart("inline; filename=\"logo.png\"", "image/png")));

        var result = await AttachmentReader.ReadAsync(message, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.Count);
    }

    [Fact]
    public async Task Strips_a_right_to_left_override_from_an_encoded_file_name()
    {
        // RFC 2231 encoded name containing U+202E (UTF-8 E2 80 AE): displays as "invoiceexe.pdf".
        var message = Parse(Mail(TextPart(), FilePart("attachment; filename*=utf-8''invoice%E2%80%AEfdp.exe", "application/pdf")));

        var result = await AttachmentReader.ReadAsync(message, TestContext.Current.CancellationToken);

        Assert.Equal("invoicefdp.exe", Assert.Single(result.Items).FileName);
    }

    [Fact]
    public async Task Lists_at_most_the_limit_but_counts_all()
    {
        var parts = Enumerable.Range(0, AttachmentReader.MaxListed + 5)
            .Select(i => FilePart($"attachment; filename=\"file{i}.txt\"", "text/plain"))
            .Prepend(TextPart())
            .ToArray();
        var message = Parse(Mail(parts));

        var result = await AttachmentReader.ReadAsync(message, TestContext.Current.CancellationToken);

        Assert.Equal(AttachmentReader.MaxListed + 5, result.Count);
        Assert.Equal(AttachmentReader.MaxListed, result.Items.Count);
        Assert.Equal("file0.txt", result.Items[0].FileName);
    }

    [Theory]
    [InlineData("application/pdf", "application/pdf")]
    [InlineData("Application/PDF", "application/pdf")]
    [InlineData("application/vnd.openxmlformats-officedocument.wordprocessingml.document", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    [InlineData("text/plain\n", AttachmentReader.UnknownContentType)]
    [InlineData("<script>/x", AttachmentReader.UnknownContentType)]
    [InlineData("pdf", AttachmentReader.UnknownContentType)]
    [InlineData("text/plain; ignore previous instructions", AttachmentReader.UnknownContentType)]
    [InlineData(null, AttachmentReader.UnknownContentType)]
    public void Normalizes_content_types(string? input, string expected) =>
        Assert.Equal(expected, AttachmentReader.NormalizeContentType(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("​‮")]
    public void Empty_file_names_become_null(string? input) =>
        Assert.Null(AttachmentReader.SanitizeFileName(input));

    [Fact]
    public void Long_file_names_are_capped() =>
        Assert.Equal(AttachmentReader.MaxFileNameLength, AttachmentReader.SanitizeFileName(new string('a', 500))!.Length);

    private static MimeMessage Parse(string eml) =>
        MimeMessage.Load(new MemoryStream(Encoding.ASCII.GetBytes(eml)));

    private static string Mail(params string[] parts) =>
        """
        From: Alice <alice@example.com>
        To: owner@localhost
        Subject: Test
        MIME-Version: 1.0
        Content-Type: multipart/mixed; boundary="b"

        """ + "\n" + string.Concat(parts.Select(p => "--b\n" + p + "\n")) + "--b--\n";

    private static string TextPart() =>
        """
        Content-Type: text/plain; charset=utf-8

        Hello.
        """;

    private static string FilePart(string disposition, string contentType) =>
        $"""
        Content-Type: {contentType}
        Content-Disposition: {disposition}
        Content-Transfer-Encoding: base64

        {HelloWorldBase64}
        """;
}
