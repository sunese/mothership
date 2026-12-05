using Mothership.Contracts;
using Mothership.Contracts.Events;

namespace Mothership.Collector.Events;

public interface IEventPublisher
{
    /// <summary>Appends the event to <see cref="Topics.MailEvents"/>. Throws if the broker does not acknowledge it.</summary>
    Task PublishAsync<TEvent>(TEvent @event, CancellationToken cancellationToken) where TEvent : IMailEvent;
}
