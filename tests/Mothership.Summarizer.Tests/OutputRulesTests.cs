using System.Text.Json.Nodes;
using Mothership.Contracts;

namespace Mothership.Summarizer.Tests;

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
    private static JsonObject Answers(string json = TestMail.DentistAnswers) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Reads_the_dentist_answers()
    {
        var decision = DecisionReader.Read(Answers());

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
        var answers = Answers();
        answers["urgency"]!["score"] = score;

        Assert.Equal(expected, DecisionReader.Read(answers).Urgency);
    }

    [Theory]
    [InlineData(0.49, false)]
    [InlineData(0.5, true)]
    public void A_yes_no_answer_is_yes_from_half(double probability, bool expected)
    {
        var answers = Answers();
        answers["phishing"]!["noul"] = probability;

        Assert.Equal(expected, DecisionReader.Read(answers).Phishing);
    }

    public static TheoryData<string, Action<JsonObject>> InvalidAnswers => new()
    {
        { "missing question", a => a.Remove("phishing") },
        { "wrong type", a => a["phishing"]!["type"] = "choice" },
        { "unknown category", a => a["category"]!["choice"] = "security" },
        { "probability above 1", a => a["action_needed"]!["noul"] = 1.5 },
        { "negative probability", a => a["ai_instructions"]!["noul"] = -0.1 },
        { "score above scale", a => a["urgency"]!["score"] = 2.5 },
        { "probability as text", a => a["phishing"]!["noul"] = "0.9" },
        { "missing chosen probability", a => a["category"]!["probabilities"] = new JsonObject() },
    };

    [Theory]
    [MemberData(nameof(InvalidAnswers))]
    public void Rejects_invalid_answers(string name, Action<JsonObject> change)
    {
        var answers = Answers();
        change(answers);

        var error = Assert.Throws<InvalidModelOutputException>(() => DecisionReader.Read(answers));
        Assert.NotNull(name);
        Assert.NotEmpty(error.Message);
    }
}
