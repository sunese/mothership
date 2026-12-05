using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Mothership.Summarizer.Telemetry;

namespace Mothership.Summarizer.Tests;

internal static class TestTelemetry
{
    public static SummarizerTelemetry Create() =>
        new(new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<IMeterFactory>());
}

/// <summary>Records every summarizer span and measurement while it lives.</summary>
internal sealed class TelemetryRecorder : IDisposable
{
    private readonly ActivityListener activities;
    private readonly MeterListener meters = new();

    public ConcurrentQueue<Activity> Spans { get; } = new();
    public ConcurrentQueue<(string Instrument, double Value, KeyValuePair<string, object?>[] Tags)> Measurements { get; } = new();

    public TelemetryRecorder()
    {
        activities = new ActivityListener
        {
            ShouldListenTo = source => source.Name == SummarizerTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = Spans.Enqueue,
        };
        ActivitySource.AddActivityListener(activities);

        meters.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == SummarizerTelemetry.Name)
                listener.EnableMeasurementEvents(instrument);
        };
        meters.SetMeasurementEventCallback<long>((i, v, tags, _) => Measurements.Enqueue((i.Name, v, tags.ToArray())));
        meters.SetMeasurementEventCallback<double>((i, v, tags, _) => Measurements.Enqueue((i.Name, v, tags.ToArray())));
        meters.Start();
    }

    /// <summary>Spans tagged with <paramref name="model"/> as the requested model.</summary>
    public Activity[] ModelSpans(string model) =>
        Spans.Where(s => (string?)s.GetTagItem("gen_ai.request.model") == model).ToArray();

    /// <summary>Measurements of <paramref name="instrument"/> tagged with <paramref name="model"/>.</summary>
    public double[] Values(string instrument, string model) =>
        Measurements
            .Where(m => m.Instrument == instrument && m.Tags.Any(t => t.Key == "gen_ai.request.model" && (string?)t.Value == model))
            .Select(m => m.Value)
            .ToArray();

    public void Dispose()
    {
        activities.Dispose();
        meters.Dispose();
    }
}
