using Mothership.Contracts.Events;
using Mothership.Summarizer.Ollama;

namespace Mothership.Summarizer.Summarization;

/// <summary>The typed fields of a mail, derived from the decision model's probabilities.</summary>
public sealed record MailDecision(
    MailCategory Category,
    MailUrgency Urgency,
    bool ActionNeeded,
    bool Phishing,
    bool AiInstructions,
    MailDecisionScores Scores);

/// <summary>
/// Checks the decision model's answers against the questions asked and applies the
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
    public static MailDecision Read(IReadOnlyDictionary<string, DecisionAnswer> answers)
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

    private static DecisionAnswer Answer(IReadOnlyDictionary<string, DecisionAnswer> answers, string name, string type) =>
        answers.TryGetValue(name, out var answer) && answer.Type == type
            ? answer
            : throw new InvalidModelOutputException($"The decision answer {name} is missing or is not of type {type}.");

    private static (MailCategory Category, double Probability) Choice(IReadOnlyDictionary<string, DecisionAnswer> answers, string name)
    {
        var answer = Answer(answers, name, "choice");
        if (answer.Choice is null || !Categories.TryGetValue(answer.Choice, out var category))
            throw new InvalidModelOutputException($"The decision answer {name} is not one of the categories asked.");
        if (answer.Probabilities is null || !answer.Probabilities.TryGetValue(answer.Choice, out var probability))
            throw new InvalidModelOutputException($"The decision answer {name} has no probability for its choice.");
        return (category, Probability(probability, name));
    }

    private static double Score(IReadOnlyDictionary<string, DecisionAnswer> answers, string name, int maxLevel)
    {
        var score = Answer(answers, name, "score").Score;
        if (score is not { } value || !double.IsFinite(value) || value < 0 || value > maxLevel)
            throw new InvalidModelOutputException($"The decision answer {name} is missing or outside 0 to {maxLevel}.");
        return value;
    }

    private static double Noul(IReadOnlyDictionary<string, DecisionAnswer> answers, string name) =>
        Answer(answers, name, "noul").Noul is { } probability
            ? Probability(probability, name)
            : throw new InvalidModelOutputException($"The decision answer {name} has no probability.");

    private static double Probability(double value, string name) =>
        double.IsFinite(value) && value is >= 0 and <= 1
            ? value
            : throw new InvalidModelOutputException($"The decision answer {name} has a probability outside 0 to 1.");
}
