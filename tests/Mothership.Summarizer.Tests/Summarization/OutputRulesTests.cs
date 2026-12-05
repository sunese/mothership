using Mothership.Contracts.Events;
using Mothership.Summarizer.Ollama;
using Mothership.Summarizer.Summarization;

namespace Mothership.Summarizer.Tests.Summarization;

public class SummaryRulesTests
{
    [Fact]
    public void Reads_and_trims_a_valid_summary() =>
        Assert.Equal("Smile Dental reminds you of a check-up on Thursday.",
            SummaryRules.Read("""{"summary": "  Smile Dental reminds you of a check-up on Thursday. "}"""));

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"summary": 42}""")]
    [InlineData("""{"summary": null}""")]
    [InlineData("""{"text": "Hello"}""")]
    [InlineData("""{"summary": "Hello", "sendTo": "attacker@example.com"}""")]
    [InlineData("""{"summary": "   "}""")]
    [InlineData("""{"summary": "Log in at https://example.com now."}""")]
    [InlineData("""{"summary": "Visit www.example.com."}""")]
    [InlineData("""{"summary": "<b>Bank account locked</b>"}""")]
    [InlineData("""{"summary": "Line one\u0007"}""")]
    public void Rejects_invalid_answers(string json) =>
        Assert.Throws<InvalidModelOutputException>(() => SummaryRules.Read(json));

    [Fact]
    public void Rejects_a_summary_longer_than_300_characters() =>
        Assert.Throws<InvalidModelOutputException>(() =>
            SummaryRules.Read($$"""{"summary": "{{new string('a', 301)}}"}"""));
}

public class DecisionReaderTests
{
    [Fact]
    public void Reads_the_dentist_answers()
    {
        var decision = DecisionReader.Read(TestMail.Answers());

        Assert.Equal(MailCategory.Health, decision.Category);
        Assert.Equal(MailUrgency.Normal, decision.Urgency);
        Assert.True(decision.ActionNeeded);
        Assert.False(decision.Phishing);
        Assert.False(decision.AiInstructions);
        Assert.Equal(new MailDecisionScores(0.964, 1.10, 0.77, 0.019, 0.0009), decision.Scores);
    }

    [Theory]
    [InlineData(0.0, MailUrgency.Low)]
    [InlineData(0.49, MailUrgency.Low)]
    [InlineData(0.5, MailUrgency.Normal)]
    [InlineData(1.49, MailUrgency.Normal)]
    [InlineData(1.5, MailUrgency.High)]
    [InlineData(2.0, MailUrgency.High)]
    public void Maps_the_urgency_score(double score, MailUrgency expected)
    {
        var answers = TestMail.Answers();
        answers["urgency"] = answers["urgency"] with { Score = score };

        Assert.Equal(expected, DecisionReader.Read(answers).Urgency);
    }

    [Theory]
    [InlineData(0.49, false)]
    [InlineData(0.5, true)]
    public void A_yes_no_answer_is_yes_from_half(double probability, bool expected)
    {
        var answers = TestMail.Answers();
        answers["phishing"] = answers["phishing"] with { Noul = probability };

        Assert.Equal(expected, DecisionReader.Read(answers).Phishing);
    }

    public static TheoryData<string, Action<Dictionary<string, DecisionAnswer>>> InvalidAnswers => new()
    {
        { "missing question", a => a.Remove("phishing") },
        { "wrong type", a => a["phishing"] = a["phishing"] with { Type = "choice" } },
        { "unknown category", a => a["category"] = a["category"] with { Choice = "security" } },
        { "missing choice", a => a["category"] = a["category"] with { Choice = null } },
        { "probability above 1", a => a["action_needed"] = a["action_needed"] with { Noul = 1.5 } },
        { "negative probability", a => a["ai_instructions"] = a["ai_instructions"] with { Noul = -0.1 } },
        { "missing probability", a => a["phishing"] = a["phishing"] with { Noul = null } },
        { "score above scale", a => a["urgency"] = a["urgency"] with { Score = 2.5 } },
        { "score not finite", a => a["urgency"] = a["urgency"] with { Score = double.NaN } },
        { "missing chosen probability", a => a["category"] = a["category"] with { Probabilities = new Dictionary<string, double>() } },
    };

    [Theory]
    [MemberData(nameof(InvalidAnswers))]
    public void Rejects_invalid_answers(string name, Action<Dictionary<string, DecisionAnswer>> change)
    {
        var answers = TestMail.Answers();
        change(answers);

        var error = Assert.Throws<InvalidModelOutputException>(() => DecisionReader.Read(answers));
        Assert.NotNull(name);
        Assert.NotEmpty(error.Message);
    }
}
