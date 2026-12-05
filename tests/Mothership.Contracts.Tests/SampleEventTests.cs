using System.Text.Json.Nodes;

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
    public void MailCollected_sample_ignores_unknown_fields()
    {
        var json = Sample(MailCollected.EventType, MailCollected.CurrentSchemaVersion);

        var @event = EventJson.Deserialize<MailCollected>(WithUnknownField(json).ToJsonString())!;

        Assert.Equal("proton-7-42", @event.MailId);
    }

    [Fact]
    public void MailSkipped_sample_ignores_unknown_fields()
    {
        var json = Sample(MailSkipped.EventType, MailSkipped.CurrentSchemaVersion);

        var @event = EventJson.Deserialize<MailSkipped>(WithUnknownField(json).ToJsonString())!;

        Assert.Equal("proton-7-43", @event.MailId);
    }
}
