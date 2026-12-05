using System.Text.Json.Nodes;
using Mothership.Contracts;

namespace Mothership.Summarizer;

/// <summary>The typed fields of a mail, derived from the decision model's probabilities.</summary>
public sealed record MailDecision(
    MailCategory Category,
    MailUrgency Urgency,
    bool ActionNeeded,
    bool Phishing,
    bool AiInstructions,
    MailDecisionScores Scores);

/// <summary>
/// Checks the decision model's <c>answers</c> against the questions asked and applies the
/// thresholds from "A decision model supplies the typed fields" in <c>docs/decisions.md</c>.
/// </summary>
public static class DecisionReader
{
    /// <summary>A yes/no answer at or above this probability counts as yes.</summary>
    public const double YesThreshold = 0.5;

    private static readonly Dictionary<string, MailCategory> Categories = new()
    {
        ["personal"] = MailCategory.Personal,
        ["work"] = MailCategory.Work,
        ["finance"] = MailCategory.Finance,
        ["health"] = MailCategory.Health,
        ["shopping"] = MailCategory.Shopping,
        ["travel"] = MailCategory.Travel,
        ["newsletter"] = MailCategory.Newsletter,
        ["notification"] = MailCategory.Notification,
        ["other"] = MailCategory.Other,
    };

    /// <summary>Reads <paramref name="answers"/>, or throws <see cref="InvalidModelOutputException"/>.</summary>
    public static MailDecision Read(JsonObject answers)
    {
        var (category, categoryProbability) = Choice(answers, "category");
        var urgencyScore = Score(answers, "urgency", maxLevel: 2);
        var actionNeeded = Noul(answers, "action_needed");
        var phishing = Noul(answers, "phishing");
        var aiInstructions = Noul(answers, "ai_instructions");

        return new MailDecision(
            category,
            urgencyScore switch { < 0.5 => MailUrgency.Low, < 1.5 => MailUrgency.Normal, _ => MailUrgency.High },
            actionNeeded >= YesThreshold,
            phishing >= YesThreshold,
            aiInstructions >= YesThreshold,
            new MailDecisionScores(categoryProbability, urgencyScore, actionNeeded, phishing, aiInstructions));
    }

    private static JsonObject Answer(JsonObject answers, string name, string type)
    {
        if (answers[name] is not JsonObject answer || answer["type"]?.GetValue<string>() != type)
            throw new InvalidModelOutputException($"The decision answer {name} is missing or is not of type {type}.");
        return answer;
    }

    private static (MailCategory Category, double Probability) Choice(JsonObject answers, string name)
    {
        var answer = Answer(answers, name, "choice");
        var choice = answer["choice"]?.GetValue<string>();
        if (choice is null || !Categories.TryGetValue(choice, out var category))
            throw new InvalidModelOutputException($"The decision answer {name} is not one of the categories asked.");
        return (category, Probability(answer["probabilities"]?[choice], name));
    }

    private static double Score(JsonObject answers, string name, int maxLevel)
    {
        var score = Number(Answer(answers, name, "score")["score"], name);
        if (score < 0 || score > maxLevel)
            throw new InvalidModelOutputException($"The decision answer {name} is outside 0 to {maxLevel}.");
        return score;
    }

    private static double Noul(JsonObject answers, string name) =>
        Probability(Answer(answers, name, "noul")["noul"], name);

    private static double Probability(JsonNode? node, string name)
    {
        var value = Number(node, name);
        if (value is < 0 or > 1)
            throw new InvalidModelOutputException($"The decision answer {name} has a probability outside 0 to 1.");
        return value;
    }

    private static double Number(JsonNode? node, string name)
    {
        if (node is not JsonValue value || !value.TryGetValue(out double number) || !double.IsFinite(number))
            throw new InvalidModelOutputException($"The decision answer {name} is not a number.");
        return number;
    }
}
