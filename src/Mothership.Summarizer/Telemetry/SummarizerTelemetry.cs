using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text;
using Confluent.Kafka;
using Mothership.Summarizer.Ollama;

namespace Mothership.Summarizer.Telemetry;

/// <summary>Traces and metrics of the summarizer, under the source and meter name <see cref="Name"/>.</summary>
/// <remarks>
/// Model calls follow the OpenTelemetry GenAI conventions (development status). The message content
/// attributes (<c>gen_ai.input.messages</c>, <c>gen_ai.output.messages</c>,
/// <c>gen_ai.system_instructions</c>) are opt-in and set only by <see cref="SetContent"/>, when
/// <see cref="TelemetryOptions.CaptureModelContent"/> is on in Development.
/// https://github.com/open-telemetry/semantic-conventions-genai/blob/main/docs/gen-ai/client-inference.md
/// https://github.com/open-telemetry/semantic-conventions-genai/blob/main/docs/gen-ai/gen-ai-metrics.md
/// https://github.com/open-telemetry/semantic-conventions-genai/blob/main/docs/gen-ai/gen-ai-token-metrics.md
/// Kafka spans: https://opentelemetry.io/docs/specs/semconv/messaging/kafka/
/// </remarks>
public sealed class SummarizerTelemetry
{
    public const string Name = "Mothership.Summarizer";
    public const string Provider = "ollama";

    /// <summary><c>gen_ai.operation.name</c> of the summary call.</summary>
    public const string ChatOperation = "chat";

    /// <summary><c>gen_ai.operation.name</c> of the decision call. Not a well-known value; the conventions allow others.</summary>
    public const string DecideOperation = "decide";

    public static readonly ActivitySource ActivitySource = new(Name);

    private readonly Histogram<double> operationDuration;
    private readonly Counter<long> inputTokens;
    private readonly Counter<long> outputTokens;
    private readonly Counter<long> mails;
    private readonly Counter<long> failedAttempts;
    private readonly Counter<long> flagged;
    private readonly Counter<long> eventsPublished;
    private readonly Counter<long> deadLettered;

    public SummarizerTelemetry(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(Name);
        operationDuration = meter.CreateHistogram<double>(
            "gen_ai.client.operation.duration", "s", "Duration of a model call.",
            advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60] });
        inputTokens = meter.CreateCounter<long>(
            "gen_ai.client.inference.usage.input_tokens", "{token}", "Input tokens sent to a model.");
        outputTokens = meter.CreateCounter<long>(
            "gen_ai.client.inference.usage.output_tokens", "{token}", "Output tokens produced by a model.");
        mails = meter.CreateCounter<long>(
            "mothership.summarizer.mails", "{mail}", "Mails handled, by outcome.");
        failedAttempts = meter.CreateCounter<long>(
            "mothership.summarizer.attempts.failed", "{attempt}", "Failed summarizing attempts, by reason.");
        flagged = meter.CreateCounter<long>(
            "mothership.summarizer.mails.flagged", "{mail}", "Summarized mails flagged by the decision model, by flag.");
        eventsPublished = meter.CreateCounter<long>(
            "mothership.summarizer.events.published", "{event}", "Events appended to the mail event topic.");
        deadLettered = meter.CreateCounter<long>(
            "mothership.summarizer.records.dead_lettered", "{record}", "Records copied to the dead-letter topic.");
    }

    /// <summary>Starts a <c>CLIENT</c> span named <c>{operation} {model}</c> for one model call.</summary>
    public static Activity? StartModelCall(string operation, string model, Uri? endpoint)
    {
        var activity = ActivitySource.StartActivity($"{operation} {model}", ActivityKind.Client);
        activity?.SetTag("gen_ai.operation.name", operation);
        activity?.SetTag("gen_ai.provider.name", Provider);
        activity?.SetTag("gen_ai.request.model", model);
        if (endpoint is not null)
        {
            activity?.SetTag("server.address", endpoint.Host);
            activity?.SetTag("server.port", endpoint.Port);
        }
        return activity;
    }

    /// <summary>Records a finished model call on its span and in the GenAI metrics.</summary>
    public void ModelCallFinished(
        Activity? activity, string operation, string model, TimeSpan duration,
        long? inputTokenCount, long? outputTokenCount, string? finishReason, Exception? error)
    {
        TagList tags = default;
        tags.Add("gen_ai.operation.name", operation);
        tags.Add("gen_ai.provider.name", Provider);
        tags.Add("gen_ai.request.model", model);

        if (error is not null)
        {
            tags.Add("error.type", error.GetType().Name);
            SetFailed(activity, error);
        }
        if (finishReason is not null)
            activity?.SetTag("gen_ai.response.finish_reasons", new[] { finishReason });
        operationDuration.Record(duration.TotalSeconds, tags);

        TagList tokenTags = default;
        tokenTags.Add("gen_ai.operation.name", operation);
        tokenTags.Add("gen_ai.provider.name", Provider);
        tokenTags.Add("gen_ai.token.modality", "text");
        tokenTags.Add("gen_ai.request.model", model);
        if (inputTokenCount is { } input)
        {
            activity?.SetTag("gen_ai.usage.input_tokens", input);
            inputTokens.Add(input, tokenTags);
        }
        if (outputTokenCount is { } output)
        {
            activity?.SetTag("gen_ai.usage.output_tokens", output);
            outputTokens.Add(output, tokenTags);
        }
    }

    public void MailHandled(string outcome, string? reason = null) =>
        mails.Add(1, new KeyValuePair<string, object?>("mothership.summarizer.outcome", outcome),
            new KeyValuePair<string, object?>("mothership.summarizer.reason", reason));

    public void AttemptFailed(string reason) =>
        failedAttempts.Add(1, new KeyValuePair<string, object?>("mothership.summarizer.reason", reason));

    public void MailFlagged(string flag) =>
        flagged.Add(1, new KeyValuePair<string, object?>("mothership.summarizer.flag", flag));

    public void EventPublished(string eventType) =>
        eventsPublished.Add(1, new KeyValuePair<string, object?>("mothership.event.type", eventType));

    public void RecordDeadLettered(string errorType) =>
        deadLettered.Add(1, new KeyValuePair<string, object?>("error.type", errorType));

    /// <summary>
    /// Starts a <c>CONSUMER</c> span named <c>process {topic}</c> for one record. The producer's
    /// context is added as a link, not as the parent, because the log is replayed.
    /// </summary>
    public static Activity? StartProcess(ConsumeResult<string, string> record)
    {
        var links = ProducerContext(record.Message.Headers) is { } producer ? new[] { new ActivityLink(producer) } : null;
        var activity = ActivitySource.StartActivity($"process {record.Topic}", ActivityKind.Consumer, parentContext: default, links: links);
        activity?.SetTag("messaging.system", "kafka");
        activity?.SetTag("messaging.operation.type", "process");
        activity?.SetTag("messaging.operation.name", "process");
        activity?.SetTag("messaging.destination.name", record.Topic);
        activity?.SetTag("messaging.consumer.group.name", SummarizerBackgroundService.GroupId);
        activity?.SetTag("messaging.destination.partition.id", record.Partition.Value.ToString());
        activity?.SetTag("messaging.kafka.offset", record.Offset.Value);
        activity?.SetTag("messaging.kafka.message.key", record.Message.Key);
        return activity;
    }

    /// <summary>Starts a <c>PRODUCER</c> span named <c>send {topic}</c>.</summary>
    public static Activity? StartSend(string topic, string key)
    {
        var activity = ActivitySource.StartActivity($"send {topic}", ActivityKind.Producer);
        activity?.SetTag("messaging.system", "kafka");
        activity?.SetTag("messaging.operation.type", "send");
        activity?.SetTag("messaging.operation.name", "send");
        activity?.SetTag("messaging.destination.name", topic);
        activity?.SetTag("messaging.kafka.message.key", key);
        return activity;
    }

    /// <summary>
    /// Sets the opt-in content attributes in the GenAI parts format, as JSON strings, which is
    /// what the Aspire dashboard's GenAI visualizer reads. Only called when
    /// <see cref="TelemetryOptions.CaptureModelContent"/> is on.
    /// </summary>
    public static void SetContent(Activity? activity, string? systemInstructions, string input, string? output)
    {
        if (activity is null)
            return;
        if (systemInstructions is not null)
            activity.SetTag("gen_ai.system_instructions", Json(new[] { new ContentPart("text", systemInstructions) }));
        activity.SetTag("gen_ai.input.messages", Json(new[] { new ContentMessage("user", [new ContentPart("text", input)]) }));
        if (output is not null)
            activity.SetTag("gen_ai.output.messages", Json(new[] { new ContentMessage("assistant", [new ContentPart("text", output)]) }));
    }

    private static string Json<T>(T value) => System.Text.Json.JsonSerializer.Serialize(value, OllamaJson.Options);

    private sealed record ContentPart(string Type, string Content);

    private sealed record ContentMessage(string Role, IReadOnlyList<ContentPart> Parts);

    public static void SetDelivered(Activity? activity, TopicPartitionOffset delivered)
    {
        activity?.SetTag("messaging.destination.partition.id", delivered.Partition.Value.ToString());
        activity?.SetTag("messaging.kafka.offset", delivered.Offset.Value);
    }

    public static void SetFailed(Activity? activity, Exception exception)
    {
        activity?.SetTag("error.type", exception.GetType().Name);
        activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
    }

    private static ActivityContext? ProducerContext(Headers? headers)
    {
        if (headers is null)
            return null;

        DistributedContextPropagator.Current.ExtractTraceIdAndState(headers,
            static (object? carrier, string name, out string? value, out IEnumerable<string>? values) =>
            {
                values = null;
                value = ((Headers)carrier!).TryGetLastBytes(name, out var bytes) ? Encoding.UTF8.GetString(bytes) : null;
            },
            out var traceParent, out var traceState);

        return ActivityContext.TryParse(traceParent, traceState, out var context) ? context : null;
    }
}
