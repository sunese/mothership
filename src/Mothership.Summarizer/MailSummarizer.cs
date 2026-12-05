using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mothership.Contracts;

namespace Mothership.Summarizer;

/// <summary>Exactly one of the two is set.</summary>
public sealed record SummaryOutcome(MailSummarized? Summarized, SummarizationFailed? Failed);

/// <summary>
/// Turns one <see cref="MailCollected"/> into a <see cref="MailSummarized"/>, or into a
/// <see cref="SummarizationFailed"/> after <see cref="LlmOptions.MaxAttempts"/> failed attempts.
/// </summary>
public sealed class MailSummarizer(
    IModelClient models,
    IOptions<LlmOptions> options,
    TimeProvider timeProvider,
    ILogger<MailSummarizer> logger)
{
    public async Task<SummaryOutcome> SummarizeAsync(MailCollected mail, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var reason = SummarizationFailureReason.ModelUnavailable;

        for (var attempt = 1; attempt <= settings.MaxAttempts; attempt++)
        {
            if (attempt > 1)
                await Task.Delay(TimeSpan.FromSeconds(settings.RetryDelaySeconds), timeProvider, cancellationToken);

            try
            {
                var answers = await models.DecideAsync(MailPrompt.MailText(mail), MailPrompt.DecisionQuestions(), cancellationToken);
                var decision = DecisionReader.Read(answers);
                var summaryJson = await models.SummarizeAsync(MailPrompt.SummaryInstructions, MailPrompt.SummaryInput(mail), cancellationToken);
                var summary = SummaryRules.Read(summaryJson);
                return new SummaryOutcome(Summarized(mail, summary, decision, settings), null);
            }
            catch (ModelUnavailableException e)
            {
                reason = SummarizationFailureReason.ModelUnavailable;
                logger.LogWarning("Attempt {Attempt} for {MailId} failed: {Error}", attempt, mail.MailId, e.Message);
            }
            catch (InvalidModelOutputException e)
            {
                reason = SummarizationFailureReason.InvalidOutput;
                logger.LogWarning("Attempt {Attempt} for {MailId} failed: {Error}", attempt, mail.MailId, e.Message);
            }
        }

        return new SummaryOutcome(null, Failed(mail, reason, settings));
    }

    private MailSummarized Summarized(MailCollected mail, string summary, MailDecision decision, LlmOptions settings)
    {
        var now = timeProvider.GetUtcNow();
        return new MailSummarized(
            SchemaVersion: MailSummarized.CurrentSchemaVersion,
            EventId: $"{mail.MailId}.summarized",
            MailId: mail.MailId,
            AccountId: mail.AccountId,
            OccurredAt: now,
            RecordedAt: now,
            CorrelationId: mail.CorrelationId,
            CausationId: mail.EventId,
            Summary: summary,
            Category: decision.Category,
            Urgency: decision.Urgency,
            ActionNeeded: decision.ActionNeeded,
            Phishing: decision.Phishing,
            AiInstructions: decision.AiInstructions,
            Scores: decision.Scores,
            Model: settings.Model,
            DecisionModel: settings.DecisionModel,
            PromptVersion: MailPrompt.Version);
    }

    private SummarizationFailed Failed(MailCollected mail, SummarizationFailureReason reason, LlmOptions settings)
    {
        var now = timeProvider.GetUtcNow();
        return new SummarizationFailed(
            SchemaVersion: SummarizationFailed.CurrentSchemaVersion,
            EventId: $"{mail.MailId}.summarization-failed",
            MailId: mail.MailId,
            AccountId: mail.AccountId,
            OccurredAt: now,
            RecordedAt: now,
            CorrelationId: mail.CorrelationId,
            CausationId: mail.EventId,
            Reason: reason,
            Attempts: settings.MaxAttempts,
            Model: settings.Model,
            DecisionModel: settings.DecisionModel,
            PromptVersion: MailPrompt.Version);
    }
}
