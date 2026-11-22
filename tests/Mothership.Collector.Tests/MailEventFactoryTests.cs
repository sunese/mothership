using System.Text.Json.Nodes;
using Mothership.BlobStore;
using Mothership.Contracts;

namespace Mothership.Collector.Tests;

public class MailEventFactoryTests
{
    private const string AccountId = "proton";
    private static readonly DateTimeOffset OccurredAt = new(2026, 11, 21, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset RecordedAt = OccurredAt.AddMilliseconds(5);
    private static readonly BlobId BodyBlobId = BlobId.FromContent("body"u8);

    private static Email SampleEmail() => new(
        Uid: 42,
        UidValidity: 7,
        Subject: "Invoice",
        Body: "body",
        From: "sender@example.com",
        Date: new DateTimeOffset(2026, 11, 20, 8, 30, 0, TimeSpan.FromHours(1)),
        Attachments: new Attachments(2, [new AttachmentInfo("a.pdf", "application/pdf", 123)]));

    private static SkippedEmail SampleSkipped() => new(
        Uid: 43,
        UidValidity: 7,
        Reason: MailSkipReason.TooLarge,
        SizeBytes: 30_000_000,
        Subject: "Holiday photos",
        From: "friend@example.com",
        Date: null);

    [Fact]
    public void Mail_id_is_derived_from_account_uid_validity_and_uid() =>
        Assert.Equal("proton-7-42", MailEventFactory.MailId(AccountId, 7, 42));

    [Fact]
    public void Mail_id_differs_per_account_and_uid_validity()
    {
        Assert.NotEqual(MailEventFactory.MailId("a", 7, 42), MailEventFactory.MailId("b", 7, 42));
        Assert.NotEqual(MailEventFactory.MailId(AccountId, 7, 42), MailEventFactory.MailId(AccountId, 8, 42));
    }

    [Fact]
    public void Same_mail_gives_the_same_event_id()
    {
        var first = MailEventFactory.Collected(AccountId, SampleEmail(), BodyBlobId, OccurredAt, RecordedAt);
        var second = MailEventFactory.Collected(AccountId, SampleEmail(), BodyBlobId, OccurredAt.AddHours(1), RecordedAt.AddHours(1));

        Assert.Equal("proton-7-42.collected", first.EventId);
        Assert.Equal(first.EventId, second.EventId);
    }

    [Fact]
    public void Collected_copies_mail_fields_and_metadata()
    {
        var @event = MailEventFactory.Collected(AccountId, SampleEmail(), BodyBlobId, OccurredAt, RecordedAt);

        Assert.Equal(MailCollected.CurrentSchemaVersion, @event.SchemaVersion);
        Assert.Equal("proton-7-42", @event.MailId);
        Assert.Equal(AccountId, @event.AccountId);
        Assert.Equal("proton-7-42", @event.CorrelationId);
        Assert.Equal(@event.EventId, @event.CausationId);
        Assert.Equal(OccurredAt, @event.OccurredAt);
        Assert.Equal(RecordedAt, @event.RecordedAt);
        Assert.Equal("Invoice", @event.Subject);
        Assert.Equal("sender@example.com", @event.From);
        Assert.Equal(BodyBlobId.ToString(), @event.BodyBlobId);
        Assert.Equal(BodySanitizer.Version, @event.BodySanitizerVersion);
        Assert.Equal(2, @event.Attachments.Count);
        Assert.Equal(new MailAttachment("a.pdf", "application/pdf", 123), Assert.Single(@event.Attachments.Items));
    }

    [Fact]
    public void Skipped_copies_reason_size_and_envelope()
    {
        var @event = MailEventFactory.Skipped(AccountId, SampleSkipped(), 25_000_000, OccurredAt, RecordedAt);

        Assert.Equal("proton-7-43.skipped", @event.EventId);
        Assert.Equal("proton-7-43", @event.MailId);
        Assert.Equal(@event.EventId, @event.CausationId);
        Assert.Equal(MailSkipReason.TooLarge, @event.Reason);
        Assert.Equal(30_000_000, @event.SizeBytes);
        Assert.Equal(25_000_000, @event.MaxBytes);
        Assert.Equal("Holiday photos", @event.Subject);
        Assert.Equal("friend@example.com", @event.From);
        Assert.Null(@event.SentAt);
    }

    [Fact]
    public void Serializes_with_camel_case_names()
    {
        var json = JsonNode.Parse(EventJson.Serialize(MailEventFactory.Collected(AccountId, SampleEmail(), BodyBlobId, OccurredAt, RecordedAt)))!;

        Assert.Equal("proton-7-42", (string?)json["mailId"]);
        Assert.Equal(BodyBlobId.ToString(), (string?)json["bodyBlobId"]);
        Assert.Equal("a.pdf", (string?)json["attachments"]!["items"]![0]!["fileName"]);
    }

    [Theory]
    [InlineData(MailSkipReason.TooLarge, "TooLarge")]
    [InlineData(MailSkipReason.SizeUnknown, "SizeUnknown")]
    public void Skip_reason_is_serialized_as_its_name(MailSkipReason reason, string expected)
    {
        var @event = MailEventFactory.Skipped(AccountId, SampleSkipped() with { Reason = reason }, 25_000_000, OccurredAt, RecordedAt);

        Assert.Equal(expected, (string?)JsonNode.Parse(EventJson.Serialize(@event))!["reason"]);
    }

    [Fact]
    public void Collected_round_trips_and_ignores_unknown_fields()
    {
        var @event = MailEventFactory.Collected(AccountId, SampleEmail(), BodyBlobId, OccurredAt, RecordedAt);
        var json = JsonNode.Parse(EventJson.Serialize(@event))!.AsObject();
        json["addedInALaterVersion"] = "ignored";

        var read = EventJson.Deserialize<MailCollected>(json.ToJsonString())!;

        Assert.Equal(@event with { Attachments = read.Attachments }, read);
        Assert.Equal(@event.Attachments.Items, read.Attachments.Items);
    }

    [Fact]
    public void Skipped_round_trips_and_ignores_unknown_fields()
    {
        var @event = MailEventFactory.Skipped(AccountId, SampleSkipped(), 25_000_000, OccurredAt, RecordedAt);
        var json = JsonNode.Parse(EventJson.Serialize(@event))!.AsObject();
        json["addedInALaterVersion"] = "ignored";

        Assert.Equal(@event, EventJson.Deserialize<MailSkipped>(json.ToJsonString()));
    }
}
