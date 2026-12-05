namespace Mothership.Contracts.Events;

/// <summary>An event on <see cref="Topics.MailEvents"/>.</summary>
public interface IMailEvent
{
    /// <summary>Value of the <c>event-type</c> header.</summary>
    static abstract string EventType { get; }

    /// <summary>Value of the <c>event-id</c> header.</summary>
    string EventId { get; }

    /// <summary>Record key.</summary>
    string MailId { get; }
}
