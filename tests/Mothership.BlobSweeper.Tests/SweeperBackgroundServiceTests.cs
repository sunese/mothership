using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mothership.BlobStore;

namespace Mothership.BlobSweeper.Tests;

public class SweeperBackgroundServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 21, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeSweeper _sweeper = new();
    private readonly ListLogger _logger = new();
    private readonly IMeterFactory _meterFactory =
        new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<IMeterFactory>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sweeps_blobs_older_than_the_retention_period()
    {
        await Service(days: 30).SweepOnceAsync(Ct);

        Assert.Equal(Now.AddDays(-30), Assert.Single(_sweeper.Cutoffs));
    }

    [Fact]
    public async Task Logs_the_number_of_deleted_blobs()
    {
        _sweeper.Deleted = 7;

        await Service().SweepOnceAsync(Ct);

        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("Deleted 7 blobs"));
    }

    [Fact]
    public async Task A_failed_sweep_is_logged_and_does_not_throw()
    {
        _sweeper.Failure = new IOException("disk gone");

        await Service().SweepOnceAsync(Ct);

        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Error && e.Exception is IOException);
    }

    [Fact]
    public async Task Cancellation_is_not_swallowed()
    {
        _sweeper.Failure = new OperationCanceledException();

        await Assert.ThrowsAsync<OperationCanceledException>(() => Service().SweepOnceAsync(Ct));
    }

    [Theory]
    [InlineData(0, 24, "Retention__Days must be at least 1.")]
    [InlineData(30, 0, "Retention__SweepIntervalHours must be at least 1.")]
    public void Invalid_settings_fail_validation(int days, int intervalHours, string expected)
    {
        var result = new RetentionOptionsValidator().Validate(null, new RetentionOptions { Days = days, SweepIntervalHours = intervalHours });

        Assert.True(result.Failed);
        Assert.Contains(expected, result.Failures!);
    }

    [Fact]
    public void Defaults_are_valid_and_keep_blobs_for_30_days()
    {
        var defaults = new RetentionOptions();

        Assert.True(new RetentionOptionsValidator().Validate(null, defaults).Succeeded);
        Assert.Equal(30, defaults.Days);
    }

    [Fact]
    public async Task Counts_deleted_blobs_and_failed_sweeps()
    {
        var recorded = new List<(string Instrument, long Value)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Scope == _meterFactory)
                l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, _, _) => recorded.Add((instrument.Name, value)));
        listener.Start();

        _sweeper.Deleted = 7;
        await Service().SweepOnceAsync(Ct);
        _sweeper.Failure = new IOException("disk gone");
        await Service().SweepOnceAsync(Ct);

        Assert.Equal(
            [("mothership.blob_sweeper.blobs.deleted", 7L), ("mothership.blob_sweeper.sweeps.failed", 1L)],
            recorded);
    }

    private SweeperBackgroundService Service(int days = 30) =>
        new(_sweeper, Options.Create(new RetentionOptions { Days = days }), new FixedTimeProvider(Now),
            new SweeperTelemetry(_meterFactory), _logger);

    private sealed class FakeSweeper : IBlobSweeper
    {
        public List<DateTimeOffset> Cutoffs { get; } = [];
        public int Deleted { get; set; }
        public Exception? Failure { get; set; }

        public Task<int> DeleteWrittenBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default)
        {
            Cutoffs.Add(cutoff);
            return Failure is null ? Task.FromResult(Deleted) : Task.FromException<int>(Failure);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class ListLogger : ILogger<SweeperBackgroundService>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), exception));
    }
}
