using MimeKit;
using Mothership.Collector.Imap;

namespace Mothership.Collector.Tests.Imap;

public class HeaderReaderTests
{
    [Fact]
    public void Drops_the_display_name() =>
        Assert.Equal("maja.holm@mail.example", HeaderReader.SenderAddress(InternetAddressList.Parse("\"Maja Holm\" <maja.holm@mail.example>")));

    [Fact]
    public void Ignores_a_display_name_that_looks_like_an_address() =>
        Assert.Equal("attacker@evil.example", HeaderReader.SenderAddress(InternetAddressList.Parse("\"bank@bank.example\" <attacker@evil.example>")));

    [Fact]
    public void Encodes_an_international_domain_as_punycode()
    {
        var from = new InternetAddressList { new MailboxAddress(null, "info@bücher.example") };

        Assert.Equal("info@xn--bcher-kva.example", HeaderReader.SenderAddress(from));
    }

    [Fact]
    public void Takes_the_first_of_several_mailboxes() =>
        Assert.Equal("a@example.com", HeaderReader.SenderAddress(InternetAddressList.Parse("a@example.com, b@example.com")));

    [Fact]
    public void Returns_null_without_a_mailbox() =>
        Assert.Null(HeaderReader.SenderAddress([]));

    [Fact]
    public void Strips_unsafe_characters_from_the_subject() =>
        Assert.Equal("Invoicefdp.exe", HeaderReader.Subject("Invoice‮fdp.exe"));

    [Fact]
    public void Caps_the_subject() =>
        Assert.Equal(HeaderReader.MaxSubjectLength, HeaderReader.Subject(new string('a', 1000))!.Length);

    [Theory]
    [InlineData(null)]
    [InlineData("​")]
    public void Returns_null_for_a_missing_or_empty_subject(string? subject) =>
        Assert.Null(HeaderReader.Subject(subject));
}
