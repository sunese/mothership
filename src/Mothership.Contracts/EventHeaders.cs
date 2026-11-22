namespace Mothership.Contracts;

/// <summary>Kafka record header names. Values are UTF-8 strings.</summary>
public static class EventHeaders
{
    /// <summary>Event type name, for example <c>MailCollected</c>.</summary>
    public const string EventType = "event-type";

    /// <summary>Deterministic event id, for example <c>&lt;mailId&gt;.collected</c>.</summary>
    public const string EventId = "event-id";
}
