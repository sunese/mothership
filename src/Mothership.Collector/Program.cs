using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mothership.Collector;
using Mothership.Collector.Checkpoints;
using Mothership.Collector.Configuration;
using Mothership.Collector.Events;
using Mothership.Collector.Imap;
using Mothership.Collector.Telemetry;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

var builder = Host.CreateApplicationBuilder(args);

// Docker Compose secrets: one file per key, named in the double-underscore form (Imap__Password).
// Added after environment variables and command-line arguments, so secret files win.
// The directory exists only in a container that is given secrets.
builder.Configuration.AddSecretFiles();

// Without credentials the owner has not turned mail on: exit without connecting to anything.
if (!ImapCredentials.AreConfigured(builder.Configuration))
{
    using var off = builder.Build();
    off.Services.GetRequiredService<ILogger<Program>>()
        .LogInformation("Mail is off: Imap__Username and Imap__Password are not set. Exiting.");
    return;
}

builder.Services.AddOptions<ImapOptions>()
    .Bind(builder.Configuration.GetRequiredSection("Imap"))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<ImapOptions>, ImapOptionsValidator>();

builder.Services.AddOptions<KafkaOptions>()
    .Configure(o => o.BootstrapServers = builder.Configuration.GetConnectionString("kafka") ?? string.Empty)
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<KafkaOptions>, KafkaOptionsValidator>();

// One idempotent producer for the app's lifetime, shared by the event publisher and the checkpoint store.
builder.Services.AddSingleton(sp => new ProducerBuilder<string, string>(new ProducerConfig
{
    BootstrapServers = sp.GetRequiredService<IOptions<KafkaOptions>>().Value.BootstrapServers,
    EnableIdempotence = true,
}).Build());

builder.Services.AddSingleton<IIMapService, ImapService>();
builder.Services.AddSingleton<IEventPublisher, EventPublisher>();
builder.Services.AddSingleton<ICheckpointStore, KafkaCheckpointStore>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<CollectorBackgroundService>();

builder.Services.AddSingleton<CollectorTelemetry>();
// Logs, traces and metrics over OTLP, configured by the standard OTEL_* environment variables.
// Nothing is exported unless OTEL_EXPORTER_OTLP_ENDPOINT is set.
// https://opentelemetry.io/docs/languages/dotnet/exporters/#otlp
builder.Logging.AddOpenTelemetry(logging =>
{
    logging.IncludeFormattedMessage = true;
    logging.IncludeScopes = true;
});
var openTelemetry = builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddSource(CollectorTelemetry.Name))
    .WithMetrics(metrics => metrics
        .AddMeter(CollectorTelemetry.Name)
        .AddRuntimeInstrumentation());
if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    openTelemetry.UseOtlpExporter();
}

// Errors to GlitchTip, which accepts the Sentry protocol. Nothing is sent unless SENTRY_DSN is set.
// Log entries at Error and above become events; earlier entries at Information and above are attached to them.
// https://docs.sentry.io/platforms/dotnet/guides/extensions-hosting/
if (builder.Configuration["SENTRY_DSN"] is { } dsn && !string.IsNullOrWhiteSpace(dsn))
{
    builder.UseSentry(dsn);
}

var host = builder.Build();

await host.RunAsync();
