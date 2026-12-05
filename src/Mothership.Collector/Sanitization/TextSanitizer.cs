using System.Globalization;
using System.Text;

namespace Mothership.Collector.Sanitization;

/// <summary>
/// Character-level cleanup for email-derived text, shared by everything the collector
/// extracts from a mail (attachment names and the body).
/// </summary>
public static class TextSanitizer
{
    /// <summary>
    /// Removes characters in the Unicode categories Cf (format, such as right-to-left
    /// overrides and zero-width characters), Cc (control), Co (private use) and Cs (surrogate),
    /// then cuts the result to at most <paramref name="maxLength"/> UTF-16 characters
    /// without splitting a character in two. A cut text ends with "…".
    /// </summary>
    /// <remarks>
    /// Works on runes, not chars, so a valid surrogate pair (an emoji, say) is judged by the
    /// character it encodes and kept. A lone surrogate is invalid UTF-16; rune enumeration
    /// turns it into U+FFFD, the replacement character, which is kept as a visible marker.
    /// </remarks>
    public static string StripUnsafeCharacters(string text, int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);

        var builder = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (!IsUnsafe(Rune.GetUnicodeCategory(rune)))
                builder.Append(rune.ToString());
        }

        return Truncate(builder.ToString(), maxLength);
    }

    /// <summary>
    /// Cuts <paramref name="text"/> to at most <paramref name="maxLength"/> UTF-16 characters
    /// without splitting a surrogate pair. A cut text ends with "…".
    /// </summary>
    public static string Truncate(string text, int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);

        if (text.Length <= maxLength)
            return text;

        // Leave room for the ellipsis (one UTF-16 char), and never end on the first half of a pair.
        var cut = maxLength - 1;
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
            cut--;

        return text[..cut] + "…";
    }

    private static bool IsUnsafe(UnicodeCategory category) => category is
        UnicodeCategory.Format or
        UnicodeCategory.Control or
        UnicodeCategory.PrivateUse or
        UnicodeCategory.Surrogate;
}
