using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mothership.Contracts.Events;
using Mothership.Summarizer.Ollama;

namespace Mothership.Summarizer.Summarization;

/// <summary>
/// The versioned prompt files and the text the models see for one mail. Every email-derived
/// value passes through <see cref="Neutralize"/>.
/// </summary>
public static partial class MailPrompt
{
    /// <summary>Version of <c>Prompts/summary.v1.txt</c> and <c>Prompts/decision-questions.v1.json</c>. Bump both file names together.</summary>
    public const int Version = 1;

    public const string StartMarker = "EMAIL START";
    public const string EndMarker = "EMAIL END";

    public static string SummaryInstructions { get; } = ReadResource($"summary.v{Version}.txt");

    /// <summary>The decision questions, keyed by question name.</summary>
    public static IReadOnlyDictionary<string, DecisionQuestion> DecisionQuestions { get; } =
        JsonSerializer.Deserialize<Dictionary<string, DecisionQuestion>>(ReadResource($"decision-questions.v{Version}.json"), OllamaJson.Options)!;

    /// <summary>
    /// Replaces <c>&lt;</c> and <c>&gt;</c> with look-alike quotation marks, so email text cannot
    /// form markup or tags, and removes copies of the start and end markers.
    /// </summary>
    public static string Neutralize(string text) =>
        Markers().Replace(text.Replace('<', '‹').Replace('>', '›'), "[marker removed]");

    /// <summary>Subject, sender, attachment names and body, neutralized, without markers.</summary>
    public static string MailText(MailCollected mail)
    {
        var text = new StringBuilder();
        text.Append("Subject: ").AppendLine(Neutralize(mail.Subject ?? "(none)"));
        text.Append("From: ").AppendLine(Neutralize(mail.From ?? "(unknown)"));
        if (mail.Attachments.Count > 0)
        {
            var names = mail.Attachments.Items.Select(a => Neutralize(a.FileName ?? "(no name)"));
            text.Append("Attachments: ").AppendLine(string.Join(", ", names));
        }
        text.AppendLine();
        text.Append(Neutralize(mail.Body));
        return text.ToString();
    }

    /// <summary>The user message for the summary call: the mail text between the markers.</summary>
    public static string SummaryInput(MailCollected mail) =>
        $"{StartMarker}\n{MailText(mail)}\n{EndMarker}";

    private static string ReadResource(string fileName)
    {
        var assembly = typeof(MailPrompt).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith($".Prompts.{fileName}", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [GeneratedRegex(@"EMAIL\s+(START|END)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Markers();
}
