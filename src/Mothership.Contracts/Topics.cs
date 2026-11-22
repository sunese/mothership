namespace Mothership.Contracts;

public static class Topics
{
    /// <summary>Permanent log of every mail event. Record key is the mail id.</summary>
    public const string MailEvents = "mail.events";

    /// <summary>Events that a consumer could not handle after bounded retries.</summary>
    public const string MailEventsDeadLetter = "mail.events.dead-letter";

    /// <summary>Compacted. The collector's checkpoint, keyed by account.</summary>
    public const string CollectorState = "mail.collector-state";
}
