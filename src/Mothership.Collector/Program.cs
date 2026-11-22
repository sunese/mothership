using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Mothership.BlobStore;
using Mothership.Collector;

var builder = Host.CreateApplicationBuilder(args);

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

builder.Services.AddBlobWriter(builder.Configuration);

var host = builder.Build();

await host.RunAsync();
