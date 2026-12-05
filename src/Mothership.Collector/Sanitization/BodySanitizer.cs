using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Mothership.Collector.Sanitization;

/// <summary>
/// Turns a mail body into capped plain text: the visible text, without markup, hidden
/// content, links or unsafe characters. Line breaks are kept.
/// </summary>
/// <remarks>
/// HTML is parsed with AngleSharp, an HTML5-compliant parser, so the element tree matches
/// what a mail client builds. Checked against AngleSharp 1.10.5 with dotnet-inspect: the parser
/// limits nesting to <see cref="HtmlParserOptions.DefaultMaximumDepth"/> (512), which bounds
/// the recursion in <see cref="AppendNode"/>.
/// </remarks>
public static class BodySanitizer
{
    /// <summary>Changes whenever the output for the same input changes.</summary>
    public const int Version = 1;

    /// <summary>Maximum length of the result, in UTF-16 characters.</summary>
    public const int MaxLength = 20_000;

    /// <summary>Input beyond this many UTF-16 characters is ignored before any processing.</summary>
    public const int MaxInputLength = 1_000_000;

    public const string LinkPlaceholder = "[link]";

    private const string TrailingPunctuation = ".,;:!?)]}'\"";

    // Elements whose content is never shown as text, or is not text.
    private static readonly HashSet<string> SkippedElements =
    [
        "head", "title", "script", "style", "template", "iframe", "frame", "object", "embed",
        "svg", "math", "canvas", "audio", "video", "img", "picture", "map", "select",
    ];

    // Elements that start and end on their own line.
    private static readonly HashSet<string> BlockElements =
    [
        "address", "article", "aside", "center", "dd", "details", "div", "dl", "dt", "fieldset",
        "figcaption", "figure", "footer", "form", "header", "hr", "li", "main", "nav", "section",
        "summary", "tr",
    ];

    // Block elements that are also separated from their neighbours by an empty line.
    private static readonly HashSet<string> ParagraphElements =
    [
        "blockquote", "h1", "h2", "h3", "h4", "h5", "h6", "ol", "p", "pre", "table", "ul",
    ];

    private static readonly HashSet<string> CellElements = ["td", "th"];

    // A scheme URL, www., mailto:, or a host name followed by a path. NonBacktracking keeps
    // matching linear in the input length; it does not support lookarounds.
    private static readonly Regex Url = new(
        @"(?:[a-z][a-z0-9+.\-]*://|www\.|mailto:)\S+|[a-z0-9\-]+(?:\.[a-z0-9\-]+)*\.[a-z]{2,}/\S*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static readonly Regex CssComment = new(
        @"/\*.*?\*/",
        RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static readonly Regex CssLength = new(
        @"^(-?\d*\.?\d+)([a-z%]*)$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>
    /// Sanitizes a mail body. When the mail has an HTML part, it is used and the text part is
    /// ignored, because the HTML part is what a mail client displays and the parts may differ.
    /// </summary>
    public static string Sanitize(string? textBody, string? htmlBody)
    {
        var text = htmlBody is not null ? HtmlToText(Cap(htmlBody)) : Cap(textBody ?? string.Empty);
        return CleanText(text);
    }

    internal static string HtmlToText(string html)
    {
        var document = new HtmlParser().ParseDocument(html);
        var builder = new StringBuilder();
        if (document.Body is { } body)
            AppendNode(body, builder, preformatted: false);
        return builder.ToString();
    }

    internal static string CleanText(string text)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        text = WhitespaceToSpace(text);

        // StripUnsafeCharacters removes \n (category Cc), so it runs per line. It also turns a lone
        // surrogate into U+FFFD, which Normalize requires.
        text = string.Join('\n', text.Split('\n').Select(line => TextSanitizer.StripUnsafeCharacters(line, int.MaxValue)));

        // NFKC folds look-alike forms such as fullwidth "ｈｔｔｐｓ：／／" before URLs are matched.
        text = text.Normalize(NormalizationForm.FormKC);
        text = WhitespaceToSpace(text);
        text = Url.Replace(text, ReplaceUrl);

        return TextSanitizer.Truncate(CollapseWhitespace(text), MaxLength);
    }

    internal static bool IsHidden(IElement element)
    {
        if (element.HasAttribute("hidden"))
            return true;

        var style = element.GetAttribute("style");
        return style is not null && IsHiddenByStyle(style);
    }

    internal static bool IsHiddenByStyle(string style)
    {
        // CSS escapes (such as "\6e one") could spell a hiding declaration this check does not
        // recognize. Inline styles in mail rarely contain them, so their presence counts as hidden.
        if (style.Contains('\\'))
            return true;

        var declarations = ParseDeclarations(CssComment.Replace(style, " "));
        string? overflow = declarations.GetValueOrDefault("overflow");

        foreach (var (property, value) in declarations)
        {
            var hidden = property switch
            {
                "display" => value == "none",
                "visibility" => value is "hidden" or "collapse",
                "mso-hide" => value == "all",
                "opacity" => TryParseLength(value, out var number, out var unit) && (unit == "%" ? number < 10 : number < 0.1),
                "font-size" => TryParseLength(value, out var number, out var unit) && (number <= 0 || (unit is "px" or "pt" && number < 3)),
                "height" or "max-height" or "width" or "max-width" =>
                    overflow == "hidden" && TryParseLength(value, out var number, out _) && number <= 0,
                "text-indent" or "left" or "top" or "margin-left" or "margin-top" =>
                    TryParseLength(value, out var number, out _) && number <= -500,
                _ => false,
            };
            if (hidden)
                return true;
        }

        return false;
    }

    private static void AppendNode(INode node, StringBuilder builder, bool preformatted)
    {
        switch (node)
        {
            case IText text:
                builder.Append(preformatted ? text.Data : WhitespaceToSpace(text.Data.Replace('\n', ' ')));
                return;

            case IElement element:
                var name = element.LocalName;
                if (SkippedElements.Contains(name) || IsHidden(element))
                    return;

                if (name == "br")
                {
                    TrimTrailingSpaces(builder);
                    builder.Append('\n');
                    return;
                }

                BreakAround(name, builder);
                if (name == "li")
                    builder.Append("- ");

                foreach (var child in element.ChildNodes)
                    AppendNode(child, builder, preformatted || name is "pre" or "textarea");

                BreakAround(name, builder);
                if (CellElements.Contains(name))
                    builder.Append(' ');
                return;

            default:
                // Comments, processing instructions and document types are not text.
                return;
        }
    }

    // Ends the current line for a block element, and adds an empty line for a paragraph element.
    // Never adds a second break where one already is.
    private static void BreakAround(string name, StringBuilder builder)
    {
        var isParagraph = ParagraphElements.Contains(name);
        if (!isParagraph && !BlockElements.Contains(name))
            return;

        TrimTrailingSpaces(builder);
        if (builder.Length == 0)
            return;

        if (builder[^1] != '\n')
            builder.Append('\n');
        if (isParagraph && (builder.Length < 2 || builder[^2] != '\n'))
            builder.Append('\n');
    }

    private static void TrimTrailingSpaces(StringBuilder builder)
    {
        while (builder.Length > 0 && builder[^1] == ' ')
            builder.Length--;
    }

    private static Dictionary<string, string> ParseDeclarations(string style)
    {
        // Later declarations win, as in CSS without !important.
        var declarations = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var declaration in style.Split(';'))
        {
            var colon = declaration.IndexOf(':');
            if (colon < 0)
                continue;

            var property = declaration[..colon].Trim().ToLowerInvariant();
            var value = declaration[(colon + 1)..].Replace("!important", "", StringComparison.OrdinalIgnoreCase);
            declarations[property] = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        }

        return declarations;
    }

    private static bool TryParseLength(string value, out double number, out string unit)
    {
        // A value with several parts (such as "0 auto") is judged by its first part.
        var first = value.Split(' ', 2)[0];
        var match = CssLength.Match(first);
        if (match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out number))
        {
            unit = match.Groups[2].Value;
            return true;
        }

        number = 0;
        unit = string.Empty;
        return false;
    }

    private static string ReplaceUrl(Match match)
    {
        // Keep sentence punctuation that follows a URL, as in "(see https://example.com)."
        var url = match.Value;
        var end = url.Length;
        while (end > 0 && TrailingPunctuation.Contains(url[end - 1]))
            end--;

        return end == 0 ? url : LinkPlaceholder + url[end..];
    }

    private static string WhitespaceToSpace(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
            builder.Append(c != '\n' && char.IsWhiteSpace(c) ? ' ' : c);
        return builder.ToString();
    }

    // Collapses runs of spaces, trims each line, and keeps at most one empty line in a row.
    private static string CollapseWhitespace(string text)
    {
        var lines = new List<string>();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = string.Join(' ', rawLine.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            if (line.Length == 0 && (lines.Count == 0 || lines[^1].Length == 0))
                continue;
            lines.Add(line);
        }

        if (lines.Count > 0 && lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);

        return string.Join('\n', lines);
    }

    private static string Cap(string text) =>
        text.Length <= MaxInputLength ? text : text[..MaxInputLength];
}
