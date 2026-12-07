using System.Text.Json.Nodes;
using Mothership.Contracts.Events;

namespace Mothership.Contracts.Tests;

public class SampleEventTests
{
    private static string Sample(string eventType, int schemaVersion) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", $"{eventType}.v{schemaVersion}.json"));

    private static JsonObject WithUnknownField(string json)
    {
        var node = JsonNode.Parse(json)!.AsObject();
        node["addedInALaterVersion"] = "ignored";
        return node;
    }

    [Fact]
    public void MailCollected_sample_round_trips_unchanged()
    {
        var json = Sample(MailCollected.EventType, MailCollected.CurrentSchemaVersion);

        var @event = EventJson.Deserialize<MailCollected>(json)!;

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(EventJson.Serialize(@event))));
    }

    [Fact]
    public void MailSkipped_sample_round_trips_unchanged()
    {
        var json = Sample(MailSkipped.EventType, MailSkipped.CurrentSchemaVersion);

        var @event = EventJson.Deserialize<MailSkipped>(json)!;

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(EventJson.Serialize(@event))));
    }

    [Fact]
    public void MailSummarized_sample_round_trips_unchanged()
    {
        var json = Sample(MailSummarized.EventType, MailSummarized.CurrentSchemaVersion);

        var @event = EventJson.Deserialize<MailSummarized>(json)!;

        Assert.Equal(MailCategory.Finance, @event.Category);
        Assert.Equal(MailUrgency.Normal, @event.Urgency);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(EventJson.Serialize(@event))));
    }

    [Fact]
    public void SummarizationStarted_sample_round_trips_unchanged()
    {
        var json = Sample(SummarizationStarted.EventType, SummarizationStarted.CurrentSchemaVersion);

        var @event = EventJson.Deserialize<SummarizationStarted>(json)!;

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(EventJson.Serialize(@event))));
    }

    [Fact]
    public void SummarizationStarted_sample_ignores_unknown_fields()
    {
        var json = Sample(SummarizationStarted.EventType, SummarizationStarted.CurrentSchemaVersion);

        var @event = EventJson.Deserialize<SummarizationStarted>(WithUnknownField(json).ToJsonString())!;

        Assert.Equal("mail-7-42", @event.MailId);
    }

    [Fact]
    public void SummarizationFailed_sample_round_trips_unchanged()
    {
        var json = Sample(SummarizationFailed.EventType, SummarizationFailed.CurrentSchemaVersion);

        var @event = EventJson.Deserialize<SummarizationFailed>(json)!;

        Assert.Equal(SummarizationFailureReason.ModelUnavailable, @event.Reason);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(EventJson.Serialize(@event))));
    }

    [Fact]
    public void MailSummarized_sample_ignores_unknown_fields()
    {
        var json = Sample(MailSummarized.EventType, MailSummarized.CurrentSchemaVersion);

        var @event = EventJson.Deserialize<MailSummarized>(WithUnknownField(json).ToJsonString())!;

        Assert.Equal("mail-7-42", @event.MailId);
    }

    [Fact]
    public void SummarizationFailed_sample_ignores_unknown_fields()
    {
        var json = Sample(SummarizationFailed.EventType, SummarizationFailed.CurrentSchemaVersion);

        var @event = EventJson.Deserialize<SummarizationFailed>(WithUnknownField(json).ToJsonString())!;

        Assert.Equal("mail-7-43", @event.MailId);
    }

    [Fact]
    public void MailCollected_sample_ignores_unknown_fields()
    {
        var json = Sample(MailCollected.EventType, MailCollected.CurrentSchemaVersion);

        var @event = EventJson.Deserialize<MailCollected>(WithUnknownField(json).ToJsonString())!;

        Assert.Equal("mail-7-42", @event.MailId);
    }

    [Fact]
    public void MailSkipped_sample_ignores_unknown_fields()
    {
        var json = Sample(MailSkipped.EventType, MailSkipped.CurrentSchemaVersion);

        var @event = EventJson.Deserialize<MailSkipped>(WithUnknownField(json).ToJsonString())!;

        Assert.Equal("mail-7-43", @event.MailId);
    }
}
