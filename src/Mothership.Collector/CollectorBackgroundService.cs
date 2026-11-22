using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mothership.BlobStore;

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
            await foreach (var mail in imapService.FetchNewEmailsAsync(checkpoint, stoppingToken))
            {
                var occurredAt = timeProvider.GetUtcNow();
                switch (mail)
                {
                    case Email email:
                        var blobId = await blobWriter.WriteAsync(Encoding.UTF8.GetBytes(email.Body), stoppingToken);
                        await eventPublisher.PublishAsync(
                            MailEventFactory.Collected(AccountId, email, blobId, occurredAt, timeProvider.GetUtcNow()),
                            stoppingToken);
                        break;
                    case SkippedEmail skipped:
                        await eventPublisher.PublishAsync(
                            MailEventFactory.Skipped(AccountId, skipped, options.Value.MaxMessageBytes, occurredAt, timeProvider.GetUtcNow()),
                            stoppingToken);
                        break;
                    default:
                        throw new InvalidOperationException($"Unhandled mail type {mail.GetType().Name}.");
                }

                // Saved after the event, so a crash in between re-collects the mail rather than losing it.
                checkpoint = new CollectorCheckpoint(mail.UidValidity, mail.Uid);
                await checkpointStore.SaveAsync(checkpoint, stoppingToken);
            }

            await Task.Delay(TimeSpan.FromSeconds(options.Value.PollingIntervalSeconds), timeProvider, stoppingToken);
        }
    }
}
