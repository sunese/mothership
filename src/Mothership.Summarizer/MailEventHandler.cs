using System.Text.Json;
using Mothership.Contracts;
using Mothership.Contracts.Events;
using Mothership.Summarizer.Events;
using Mothership.Summarizer.Summarization;

namespace Mothership.Summarizer;

/// <summary>Handles one record from <see cref="Topics.MailEvents"/>. Other event types are ignored.</summary>
public sealed class MailEventHandler(MailSummarizer summarizer, IEventPublisher publisher)
{
    /// <summary>
    /// Appends <see cref="SummarizationStarted"/> for a <see cref="MailCollected"/>, summarizes it and
    /// appends the result. Throws <see cref="JsonException"/> for a record that cannot be read, and
    /// whatever the broker throws if an event cannot be appended.
    /// </summary>
    public async Task HandleAsync(string? eventType, string? value, CancellationToken cancellationToken)
    {
        if (eventType != MailCollected.EventType)
            return;

        var mail = EventJson.Deserialize<MailCollected>(value ?? throw new JsonException("The record has no value."))
            ?? throw new JsonException("The record value is null.");
        if (string.IsNullOrEmpty(mail.MailId) || mail.Body is null)
            throw new JsonException("The MailCollected event has no mail id or body.");

        await publisher.PublishAsync(summarizer.Started(mail), cancellationToken);
        var outcome = await summarizer.SummarizeAsync(mail, cancellationToken);
        if (outcome.Summarized is { } summarized)
            await publisher.PublishAsync(summarized, cancellationToken);
        else
            await publisher.PublishAsync(outcome.Failed!, cancellationToken);
    }
}
