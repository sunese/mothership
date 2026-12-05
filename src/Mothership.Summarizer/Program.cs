using Confluent.Kafka;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Mothership.Summarizer;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddOptions<LlmOptions>()
    .Bind(builder.Configuration.GetRequiredSection("Llm"))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<LlmOptions>, LlmOptionsValidator>();

builder.Services.AddOptions<KafkaOptions>()
    .Configure(o => o.BootstrapServers = builder.Configuration.GetConnectionString("kafka") ?? string.Empty)
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<KafkaOptions>, KafkaOptionsValidator>();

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
    return new OllamaClient(http, llm);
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

await builder.Build().RunAsync();
