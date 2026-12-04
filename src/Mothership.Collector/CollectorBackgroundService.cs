using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mothership.BlobStore;
using Mothership.Contracts;

namespace Mothership.Collector;

public class CollectorBackgroundService(
    IIMapService imapService,
    IBlobWriter blobWriter,
    IEventPublisher eventPublisher,
    ICheckpointStore checkpointStore,
    TimeProvider timeProvider,
    IOptions<ImapOptions> options,
    ILogger<CollectorBackgroundService> logger) : BackgroundService
{
    private string AccountId => options.Value.AccountId;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var checkpoint = await checkpointStore.LoadAsync(stoppingToken);
        logger.LogInformation("Starting from checkpoint {Checkpoint}.", checkpoint?.ToString() ?? "none");

        while (!stoppingToken.IsCancellationRequested)
        {
            checkpoint = await PollAsync(checkpoint, stoppingToken);
            await Task.Delay(TimeSpan.FromSeconds(options.Value.PollingIntervalSeconds), timeProvider, stoppingToken);
        }
    }

    /// <summary>Collects every new mail, one span per poll and one child span per mail.</summary>
    private async Task<CollectorCheckpoint?> PollAsync(CollectorCheckpoint? checkpoint, CancellationToken stoppingToken)
    {
        using var poll = CollectorTelemetry.ActivitySource.StartActivity("poll inbox");
        var collected = 0;
        try
        {
            await foreach (var mail in imapService.FetchNewEmailsAsync(checkpoint, stoppingToken))
            {
                using var activity = CollectorTelemetry.ActivitySource.StartActivity("collect mail");
                var occurredAt = timeProvider.GetUtcNow();
                IMailEvent mailEvent;
                switch (mail)
                {
                    case Email email:
                        var blobId = await blobWriter.WriteAsync(Encoding.UTF8.GetBytes(email.Body), stoppingToken);
                        var mailCollected = MailEventFactory.Collected(AccountId, email, blobId, occurredAt, timeProvider.GetUtcNow());
                        await eventPublisher.PublishAsync(mailCollected, stoppingToken);
                        mailEvent = mailCollected;
                        break;
                    case SkippedEmail skipped:
                        var mailSkipped = MailEventFactory.Skipped(AccountId, skipped, options.Value.MaxMessageBytes, occurredAt, timeProvider.GetUtcNow());
                        await eventPublisher.PublishAsync(mailSkipped, stoppingToken);
                        mailEvent = mailSkipped;
                        break;
                    default:
                        throw new InvalidOperationException($"Unhandled mail type {mail.GetType().Name}.");
                }
                activity?.SetTag("mothership.mail.id", mailEvent.MailId);

                // Saved after the event, so a crash in between re-collects the mail rather than losing it.
                checkpoint = new CollectorCheckpoint(mail.UidValidity, mail.Uid);
                await checkpointStore.SaveAsync(checkpoint, stoppingToken);
                collected++;
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            CollectorTelemetry.SetFailed(poll, e);
            throw;
        }

        poll?.SetTag("mothership.collector.mails", collected);
        return checkpoint;
    }
}
