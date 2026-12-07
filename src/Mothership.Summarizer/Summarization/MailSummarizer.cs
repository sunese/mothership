using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mothership.Contracts.Events;
using Mothership.Summarizer.Configuration;
using Mothership.Summarizer.Ollama;
using Mothership.Summarizer.Telemetry;

namespace Mothership.Summarizer.Summarization;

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
    SummarizerTelemetry telemetry,
    ILogger<MailSummarizer> logger)
{
    /// <summary>The event to append before <see cref="SummarizeAsync"/>.</summary>
    public SummarizationStarted Started(MailCollected mail)
    {
        var settings = options.Value;
        var now = timeProvider.GetUtcNow();
        return new SummarizationStarted(
            SchemaVersion: SummarizationStarted.CurrentSchemaVersion,
            EventId: $"{mail.MailId}.summarization-started",
            MailId: mail.MailId,
            AccountId: mail.AccountId,
            OccurredAt: now,
            RecordedAt: now,
            CorrelationId: mail.CorrelationId,
            CausationId: mail.EventId,
            Model: settings.Model,
            DecisionModel: settings.DecisionModel,
            PromptVersion: MailPrompt.Version);
    }

    /// <summary>
    /// One span per mail, with the model calls of every attempt as children. Logs and tags carry
    /// the mail id, attempt numbers, reasons and the typed decision, never mail text or model output.
    /// </summary>
    public async Task<SummaryOutcome> SummarizeAsync(MailCollected mail, CancellationToken cancellationToken)
    {
        using var activity = SummarizerTelemetry.ActivitySource.StartActivity("summarize mail");
        activity?.SetTag("mothership.mail.id", mail.MailId);
        var started = timeProvider.GetTimestamp();
        var settings = options.Value;
        var reason = SummarizationFailureReason.ModelUnavailable;

        for (var attempt = 1; attempt <= settings.MaxAttempts; attempt++)
        {
            if (attempt > 1)
                await Task.Delay(TimeSpan.FromSeconds(settings.RetryDelaySeconds), timeProvider, cancellationToken);

            try
            {
                var answers = await models.DecideAsync(MailPrompt.MailText(mail), MailPrompt.DecisionQuestions, cancellationToken);
                var decision = DecisionReader.Read(answers);
                var summaryJson = await models.SummarizeAsync(MailPrompt.SummaryInstructions, MailPrompt.SummaryInput(mail), cancellationToken);
                var summary = SummaryRules.Read(summaryJson);

                RecordSummarized(activity, mail, decision, attempt, timeProvider.GetElapsedTime(started));
                return new SummaryOutcome(Summarized(mail, summary, decision, settings), null);
            }
            catch (ModelUnavailableException e)
            {
                reason = SummarizationFailureReason.ModelUnavailable;
                RecordFailedAttempt(mail, attempt, reason, e);
            }
            catch (InvalidModelOutputException e)
            {
                reason = SummarizationFailureReason.InvalidOutput;
                RecordFailedAttempt(mail, attempt, reason, e);
            }
        }

        activity?.SetTag("mothership.summarizer.attempts", settings.MaxAttempts);
        activity?.SetTag("mothership.summarizer.outcome", "failed");
        activity?.SetStatus(ActivityStatusCode.Error, reason.ToString());
        telemetry.MailHandled("failed", reason.ToString());
        logger.LogWarning("Summarizing {MailId} failed after {Attempts} attempts: {Reason}. Took {DurationMs:F0} ms.",
            mail.MailId, settings.MaxAttempts, reason, timeProvider.GetElapsedTime(started).TotalMilliseconds);
        return new SummaryOutcome(null, Failed(mail, reason, settings));
    }

    private void RecordSummarized(Activity? activity, MailCollected mail, MailDecision decision, int attempts, TimeSpan duration)
    {
        activity?.SetTag("mothership.summarizer.attempts", attempts);
        activity?.SetTag("mothership.summarizer.outcome", "summarized");
        activity?.SetTag("mothership.mail.category", decision.Category.ToString());
        activity?.SetTag("mothership.mail.urgency", decision.Urgency.ToString());
        activity?.SetTag("mothership.mail.phishing", decision.Phishing);
        activity?.SetTag("mothership.mail.ai_instructions", decision.AiInstructions);

        telemetry.MailHandled("summarized");
        if (decision.Phishing)
            telemetry.MailFlagged("phishing");
        if (decision.AiInstructions)
            telemetry.MailFlagged("ai_instructions");

        logger.LogInformation(
            "Summarized {MailId} in {Attempts} attempt(s), {DurationMs:F0} ms: {Category}, {Urgency}, action {ActionNeeded}, phishing {Phishing}, AI instructions {AiInstructions}.",
            mail.MailId, attempts, duration.TotalMilliseconds, decision.Category, decision.Urgency,
            decision.ActionNeeded, decision.Phishing, decision.AiInstructions);
    }

    private void RecordFailedAttempt(MailCollected mail, int attempt, SummarizationFailureReason reason, Exception error)
    {
        telemetry.AttemptFailed(reason.ToString());
        Activity.Current?.AddEvent(new ActivityEvent("attempt failed",
            tags: new ActivityTagsCollection
            {
                ["mothership.summarizer.attempt"] = attempt,
                ["mothership.summarizer.reason"] = reason.ToString(),
            }));
        // The message is one of the fixed texts in OllamaClient, SummaryRules or DecisionReader; it quotes no mail content.
        logger.LogWarning("Attempt {Attempt} for {MailId} failed ({Reason}): {Error}", attempt, mail.MailId, reason, error.Message);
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
