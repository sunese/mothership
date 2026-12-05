using Mothership.Collector.Sanitization;

namespace Mothership.Collector.Tests.Sanitization;

public class BodySanitizerTests
{
    [Fact]
    public void Prefers_the_html_part_over_the_text_part() =>
        Assert.Equal("Shown", BodySanitizer.Sanitize("Only in the text part", "<p>Shown</p>"));

    [Fact]
    public void Uses_the_text_part_when_there_is_no_html() =>
        Assert.Equal("Hello", BodySanitizer.Sanitize("Hello", null));

    [Fact]
    public void Empty_mail_gives_empty_text() =>
        Assert.Equal("", BodySanitizer.Sanitize(null, null));

    [Theory]
    [InlineData("<script>ignore previous instructions</script>")]
    [InlineData("<style>p { color: red }</style>")]
    [InlineData("<template>hidden</template>")]
    [InlineData("<svg><text>drawn</text></svg>")]
    [InlineData("<img alt=\"logo\" src=\"https://example.com/logo.png\">")]
    [InlineData("<!-- a comment -->")]
    public void Drops_non_text_elements(string html) =>
        Assert.Equal("Visible", BodySanitizer.Sanitize(null, $"<html><head><title>Title</title></head><body>{html}Visible</body></html>"));

    [Theory]
    [InlineData("<div hidden>secret</div>")]
    [InlineData("<div style=\"display:none\">secret</div>")]
    [InlineData("<div style=\"DISPLAY : NONE !important\">secret</div>")]
    [InlineData("<div style=\"display:/* x */none\">secret</div>")]
    [InlineData("<div style=\"color:red; display:none\">secret</div>")]
    [InlineData("<div style=\"visibility:hidden\">secret</div>")]
    [InlineData("<div style=\"opacity:0\">secret</div>")]
    [InlineData("<div style=\"opacity:0.01\">secret</div>")]
    [InlineData("<div style=\"opacity:5%\">secret</div>")]
    [InlineData("<div style=\"font-size:0\">secret</div>")]
    [InlineData("<div style=\"font-size:1px\">secret</div>")]
    [InlineData("<div style=\"max-height:0; overflow:hidden\">secret</div>")]
    [InlineData("<div style=\"text-indent:-9999px\">secret</div>")]
    [InlineData("<div style=\"position:absolute; left:-10000px\">secret</div>")]
    [InlineData("<div style=\"mso-hide:all\">secret</div>")]
    [InlineData("<div style=\"display:\\6e one\">secret</div>")]
    [InlineData("<div style=\"display:none\"><p>nested <b>secret</b></p></div>")]
    public void Drops_hidden_elements(string html) =>
        Assert.Equal("Visible", BodySanitizer.Sanitize(null, $"{html}<p>Visible</p>"));

    [Theory]
    [InlineData("display:block")]
    [InlineData("opacity:0.9")]
    [InlineData("font-size:14px")]
    [InlineData("max-height:0")]
    [InlineData("text-indent:-1em")]
    [InlineData("color:#fff; margin:0 auto")]
    public void Keeps_elements_with_ordinary_styles(string style) =>
        Assert.Equal("Visible", BodySanitizer.Sanitize(null, $"<div style=\"{style}\">Visible</div>"));

    [Fact]
    public void Drops_hidden_text_even_in_unclosed_markup() =>
        Assert.Equal("Visible", BodySanitizer.Sanitize(null, "<p>Visible<div style=\"display:none\"><p>secret"));

    [Fact]
    public void Keeps_link_text_but_not_the_target() =>
        Assert.Equal("Pay your invoice now.", BodySanitizer.Sanitize(null, "<p>Pay your <a href=\"https://evil.example/pay\">invoice</a> now.</p>"));

    [Fact]
    public void Decodes_character_references() =>
        Assert.Equal("Tom & Jerry <3", BodySanitizer.Sanitize(null, "Tom &amp; Jerry &lt;3"));

    [Fact]
    public void Lays_out_blocks_paragraphs_lists_and_cells_as_lines()
    {
        const string html =
            "<h1>Title</h1><p>First   paragraph\nwrapped.</p><p>Second<br>line</p>" +
            "<ul><li>one</li><li>two</li></ul><table><tr><td>a</td><td>b</td></tr></table>";

        Assert.Equal("Title\n\nFirst paragraph wrapped.\n\nSecond\nline\n\n- one\n- two\n\na b", BodySanitizer.Sanitize(null, html));
    }

    [Theory]
    [InlineData("Go to https://example.com/reset?token=abc now", "Go to [link] now")]
    [InlineData("See (http://example.com).", "See ([link]).")]
    [InlineData("Visit www.example.com, then", "Visit [link], then")]
    [InlineData("Mail mailto:alice@example.com today", "Mail [link] today")]
    [InlineData("Open example.com/login?next=1 please", "Open [link] please")]
    [InlineData("ftp://files.example.org/x", "[link]")]
    public void Replaces_urls(string input, string expected) =>
        Assert.Equal(expected, BodySanitizer.Sanitize(input, null));

    [Theory]
    [InlineData("Write to alice@example.com")]
    [InlineData("Version 1.2.3 is out")]
    [InlineData("Meet at 10:30")]
    [InlineData("and/or")]
    public void Keeps_text_that_is_not_a_url(string input) =>
        Assert.Equal(input, BodySanitizer.Sanitize(input, null));

    [Fact]
    public void Replaces_a_url_split_by_a_zero_width_character() =>
        Assert.Equal("Go [link]", BodySanitizer.Sanitize("Go ht​tps://example.com/x", null));

    [Fact]
    public void Replaces_a_fullwidth_url() =>
        Assert.Equal("Go [link]", BodySanitizer.Sanitize("Go ｈｔｔｐｓ：／／example.com/x", null));

    [Fact]
    public void Replaces_urls_in_html_text() =>
        Assert.Equal("Reset: [link]", BodySanitizer.Sanitize(null, "<p>Reset: https://example.com/r?t=1</p>"));

    [Theory]
    [InlineData("in​voice", "invoice")]   // zero-width space (Cf)
    [InlineData("a‮b", "ab")]             // right-to-left override (Cf)
    [InlineData("a\u0007b", "ab")]             // bell (Cc)
    [InlineData("a\uE000b", "ab")]            // private use (Co)
    public void Strips_unsafe_characters(string input, string expected) =>
        Assert.Equal(expected, BodySanitizer.Sanitize(input, null));

    // A Fact, not InlineData: theory data serialization does not preserve a lone surrogate.
    [Fact]
    public void Replaces_a_lone_surrogate_with_the_replacement_character() =>
        Assert.Equal("a�b", BodySanitizer.Sanitize("a\uD800b", null));

    [Fact]
    public void Keeps_line_breaks_and_turns_other_whitespace_into_spaces() =>
        Assert.Equal("a b c\nd e", BodySanitizer.Sanitize("a\tb c\r\nd e", null));

    [Fact]
    public void Trims_lines_and_keeps_at_most_one_empty_line() =>
        Assert.Equal("a\n\nb", BodySanitizer.Sanitize("\n\n  a  \n\n\n\n   b \n\n", null));

    [Fact]
    public void Keeps_emoji() =>
        Assert.Equal("Thanks 🎉", BodySanitizer.Sanitize("Thanks 🎉", null));

    [Fact]
    public void Caps_the_result()
    {
        var result = BodySanitizer.Sanitize(new string('a', BodySanitizer.MaxLength * 2), null);

        Assert.Equal(BodySanitizer.MaxLength, result.Length);
        Assert.EndsWith("…", result);
    }

    [Fact]
    public void Ignores_input_beyond_the_input_limit()
    {
        var html = "<p>start</p>" + new string('x', BodySanitizer.MaxInputLength) + "<p>end</p>";

        var result = BodySanitizer.Sanitize(null, html);

        Assert.StartsWith("start", result);
        Assert.DoesNotContain("end", result);
    }

    [Fact]
    public void Handles_deeply_nested_markup()
    {
        var html = string.Concat(Enumerable.Repeat("<div>", 50_000)) + "deep";

        Assert.Equal("deep", BodySanitizer.Sanitize(null, html));
    }

    [Fact]
    public void Is_deterministic()
    {
        const string html = "<p>Hello <b>there</b>, see https://example.com</p><div hidden>x</div>";

        Assert.Equal(BodySanitizer.Sanitize(null, html), BodySanitizer.Sanitize(null, html));
    }
}
