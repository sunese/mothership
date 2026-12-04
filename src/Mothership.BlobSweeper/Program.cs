using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mothership.BlobStore;
using Mothership.BlobSweeper;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddOptions<RetentionOptions>()
    .Bind(builder.Configuration.GetSection(RetentionOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<RetentionOptions>, RetentionOptionsValidator>();

builder.Services.AddBlobSweeper(builder.Configuration);
builder.Services.AddHostedService<SweeperBackgroundService>();

builder.Services.AddSingleton<SweeperTelemetry>();
// Logs, traces and metrics over OTLP, configured by the standard OTEL_* environment variables.
// Nothing is exported unless OTEL_EXPORTER_OTLP_ENDPOINT is set.
// https://opentelemetry.io/docs/languages/dotnet/exporters/#otlp
builder.Logging.AddOpenTelemetry(logging =>
{
    logging.IncludeFormattedMessage = true;
    logging.IncludeScopes = true;
});
var openTelemetry = builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddSource(SweeperTelemetry.Name))
    .WithMetrics(metrics => metrics
        .AddMeter(SweeperTelemetry.Name)
        .AddRuntimeInstrumentation());
if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    openTelemetry.UseOtlpExporter();
}

var host = builder.Build();

await host.RunAsync();
