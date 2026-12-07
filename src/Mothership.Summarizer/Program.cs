using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mothership.Summarizer;
using Mothership.Summarizer.Configuration;
using Mothership.Summarizer.Events;
using Mothership.Summarizer.Network;
using Mothership.Summarizer.Ollama;
using Mothership.Summarizer.Summarization;
using Mothership.Summarizer.Telemetry;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

var builder = Host.CreateApplicationBuilder(args);

// The summarizer handles mail only, so with mail off it has nothing to do.
if (!MailSwitch.IsOn(builder.Configuration))
{
    using var off = builder.Build();
    off.Services.GetRequiredService<ILogger<Program>>()
        .LogInformation("Mail is off: Mail__Enabled is not true. Exiting.");
    return;
}

builder.Services.AddOptions<LlmOptions>()
    .Bind(builder.Configuration.GetRequiredSection("Llm"))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<LlmOptions>, LlmOptionsValidator>();

builder.Services.AddOptions<KafkaOptions>()
    .Configure(o => o.BootstrapServers = builder.Configuration.GetConnectionString("kafka") ?? string.Empty)
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<KafkaOptions>, KafkaOptionsValidator>();

builder.Services.AddOptions<TelemetryOptions>()
    .Bind(builder.Configuration.GetSection("Telemetry"))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<TelemetryOptions>, TelemetryOptionsValidator>();
builder.Services.AddSingleton<SummarizerTelemetry>();

// Every connection to Ollama goes through LocalNetwork.ConnectAsync, which refuses
// addresses outside the local network.
builder.Services.AddSingleton<IModelClient>(sp =>
{
    var llm = sp.GetRequiredService<IOptions<LlmOptions>>();
    var http = new HttpClient(new SocketsHttpHandler { ConnectCallback = LocalNetwork.ConnectAsync })
    {
        BaseAddress = new Uri(llm.Value.Endpoint.TrimEnd('/') + "/"),
        Timeout = TimeSpan.FromSeconds(llm.Value.TimeoutSeconds),
    };
    return new OllamaClient(http, llm, sp.GetRequiredService<SummarizerTelemetry>(), sp.GetRequiredService<IOptions<TelemetryOptions>>());
});

builder.Services.AddSingleton(sp => new ProducerBuilder<string, string>(new ProducerConfig
{
    BootstrapServers = sp.GetRequiredService<IOptions<KafkaOptions>>().Value.BootstrapServers,
    EnableIdempotence = true,
}).Build());

builder.Services.AddSingleton(sp => new ConsumerBuilder<string, string>(new ConsumerConfig
{
    BootstrapServers = sp.GetRequiredService<IOptions<KafkaOptions>>().Value.BootstrapServers,
    GroupId = SummarizerBackgroundService.GroupId,
    EnableAutoCommit = false,
    AutoOffsetReset = AutoOffsetReset.Earliest,
}).Build());

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IEventPublisher, EventPublisher>();
builder.Services.AddSingleton<MailSummarizer>();
builder.Services.AddSingleton<MailEventHandler>();
builder.Services.AddHostedService<SummarizerBackgroundService>();

// Logs, traces and metrics over OTLP, configured by the standard OTEL_* environment variables.
// Nothing is exported unless OTEL_EXPORTER_OTLP_ENDPOINT is set, and only to the local network.
// https://opentelemetry.io/docs/languages/dotnet/exporters/#otlp
// System.Net.Http traces and metrics are built into .NET 9 and later:
// https://learn.microsoft.com/dotnet/core/diagnostics/distributed-tracing-builtin-activities
builder.Logging.AddOpenTelemetry(logging =>
{
    logging.IncludeFormattedMessage = true;
    logging.IncludeScopes = true;
});
var openTelemetry = builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing
        .AddSource(SummarizerTelemetry.Name)
        .AddSource("System.Net.Http"))
    .WithMetrics(metrics => metrics
        .AddMeter(SummarizerTelemetry.Name)
        .AddMeter("System.Net.Http")
        .AddRuntimeInstrumentation());
if (OtlpEndpoints.Configured(builder.Configuration) is { Count: > 0 } endpoints)
{
    await OtlpEndpoints.RequireLocalAsync(endpoints);
    openTelemetry.UseOtlpExporter();
}

await builder.Build().RunAsync();
