using Mothership.Collector.Sanitization;

namespace Mothership.Collector.Tests.Sanitization;

public class TextSanitizerTests
{
    [Theory]
    [InlineData("invoice‮fdp.exe", "invoicefdp.exe")] // right-to-left override (Cf)
    [InlineData("in​voice", "invoice")]               // zero-width space (Cf)
    [InlineData("bell\u0007tab\tnl\n", "belltabnl")]        // controls (Cc)
    [InlineData("privateuse", "privateuse")]          // private use (Co)
    public void Removes_unsafe_categories(string input, string expected) =>
        Assert.Equal(expected, TextSanitizer.StripUnsafeCharacters(input, 100));

    [Fact]
    public void Keeps_valid_surrogate_pairs() =>
        Assert.Equal("clip 📎", TextSanitizer.StripUnsafeCharacters("clip 📎", 100));

    [Fact]
    public void Replaces_a_lone_surrogate_with_the_replacement_character() =>
        Assert.Equal("a�b", TextSanitizer.StripUnsafeCharacters("a\uD800b", 100));

    [Fact]
    public void Does_not_cut_text_that_fits_exactly() =>
        Assert.Equal("abcde", TextSanitizer.StripUnsafeCharacters("abcde", 5));

    [Fact]
    public void Cuts_long_text_to_the_limit_with_an_ellipsis()
    {
        var result = TextSanitizer.StripUnsafeCharacters("abcdefgh", 5);

        Assert.Equal("abcd…", result);
        Assert.Equal(5, result.Length);
    }

    [Fact]
    public void Measures_the_limit_after_stripping() =>
        Assert.Equal("abcde", TextSanitizer.StripUnsafeCharacters("a​b​c​d​e", 5));

    [Fact]
    public void Never_cuts_a_surrogate_pair_in_half() =>
        Assert.Equal("a…", TextSanitizer.StripUnsafeCharacters("a😀bc", 3));

    [Fact]
    public void Rejects_a_limit_below_one() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TextSanitizer.StripUnsafeCharacters("a", 0));
}
