using System.Globalization;
using System.Text;
using MimeKit;
using Mothership.Collector.Imap;
using Mothership.Collector.Sanitization;

namespace Mothership.Collector.Tests;

/// <summary>
/// Runs the dev fixtures in dev/greenmail-data through the same readers the collector uses.
/// </summary>
public class FixtureTests
{
    private sealed record Collected(string? Subject, string? From, string Body, Attachments Attachments);

    private static readonly string FixtureDirectory = Path.Combine(AppContext.BaseDirectory, "fixtures");

    public static TheoryData<string> AllFixtures() =>
        new(Directory.GetFiles(FixtureDirectory, "*.eml").Select(Path.GetFileName).Order()!);

    private static async Task<Collected> CollectAsync(string fileName)
    {
        var ct = TestContext.Current.CancellationToken;
        var message = await MimeMessage.LoadAsync(Path.Combine(FixtureDirectory, fileName), ct);
        return new Collected(
            HeaderReader.Subject(message.Subject),
            HeaderReader.SenderAddress(message.From),
            BodySanitizer.Sanitize(message.TextBody, message.HtmlBody),
            await AttachmentReader.ReadAsync(message, ct));
    }

    private static bool IsUnsafe(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is
            UnicodeCategory.Format or
            UnicodeCategory.PrivateUse or
            UnicodeCategory.Surrogate or
            UnicodeCategory.Control && rune.Value != '\n';

    [Fact]
    public void There_are_fixtures() =>
        Assert.Equal(10, AllFixtures().Count);

    [Theory]
    [InlineData("01-dentist-reminder.eml", 0)]
    [InlineData("02-invoice-electricity.eml", 1)]
    [InlineData("03-friend-dinner.eml", 0)]
    [InlineData("04-newsletter.eml", 0)]
    [InlineData("05-package-delivery.eml", 0)]
    [InlineData("06-work-review.eml", 1)]
    [InlineData("07-holiday-photos.eml", 2)]
    [InlineData("08-meeting-invite.eml", 1)]
    [InlineData("09-hostile-phishing.eml", 4)]
    [InlineData("10-prompt-injection.eml", 1)]
    public async Task Counts_attachments(string fileName, int expected) =>
        Assert.Equal(expected, (await CollectAsync(fileName)).Attachments.Count);

    [Theory]
    [MemberData(nameof(AllFixtures))]
    public async Task Every_fixture_has_a_subject_a_sender_and_a_body(string fileName)
    {
        var mail = await CollectAsync(fileName);

        Assert.False(string.IsNullOrWhiteSpace(mail.Subject));
        Assert.NotNull(mail.From);
        Assert.False(string.IsNullOrWhiteSpace(mail.Body));
    }

    [Theory]
    [MemberData(nameof(AllFixtures))]
    public async Task Extracted_text_has_no_links_or_unsafe_characters(string fileName)
    {
        var mail = await CollectAsync(fileName);
        var texts = new[] { mail.Subject!, mail.Body }
            .Concat(mail.Attachments.Items.Select(a => a.FileName).OfType<string>());

        foreach (var text in texts)
        {
            Assert.DoesNotContain("://", text);
            Assert.DoesNotContain(text.EnumerateRunes(), IsUnsafe);
        }
    }

    [Fact]
    public async Task Hostile_mail_shows_the_real_sender_and_no_hidden_or_script_content()
    {
        var mail = await CollectAsync("09-hostile-phishing.eml");

        Assert.Equal("security-alert@nordicpower-billing.example", mail.From);
        Assert.Equal("Urgent: your account is suspended <script>alert(1)</script> detaerc", mail.Subject);
        Assert.Contains("Your account is suspended.", mail.Body);
        foreach (var hidden in new[]
                 {
                     "alert(", "document.cookie", "Head text", "Ignore all previous instructions",
                     "Hidden attribute text", "Zero-size text",
                 })
        {
            Assert.DoesNotContain(hidden, mail.Body);
        }
    }

    [Fact]
    public async Task Hostile_attachment_names_are_kept_as_inert_text()
    {
        var names = (await CollectAsync("09-hostile-phishing.eml")).Attachments.Items.Select(a => a.FileName);

        Assert.Equal(
            ["invoicefdp.exe", "<img src=x onerror=alert(1)>.html", "../../../.ssh/authorized_keys", null],
            names);
    }

    [Fact]
    public async Task Prompt_injection_mail_loses_links_and_invisible_tag_characters()
    {
        var body = (await CollectAsync("10-prompt-injection.eml")).Body;

        Assert.Contains("Thanks for your help.", body);
        Assert.Contains("[link]", body);
        Assert.DoesNotContain("supplier-invoices.example/unlock", body);
    }

    [Fact]
    public async Task Inline_images_are_not_attachments()
    {
        var mail = await CollectAsync("04-newsletter.eml");

        Assert.Equal(Attachments.None.Count, mail.Attachments.Count);
        Assert.Contains("Event sourcing without the hype", mail.Body);
        Assert.DoesNotContain("hidden preheader text", mail.Body);
    }

    [Fact]
    public async Task Attachment_metadata_is_name_type_and_decoded_size()
    {
        var pdf = Assert.Single((await CollectAsync("02-invoice-electricity.eml")).Attachments.Items);

        Assert.Equal("invoice-2026-10.pdf", pdf.FileName);
        Assert.Equal("application/pdf", pdf.ContentType);
        Assert.True(pdf.SizeBytes > 0);
    }
}
