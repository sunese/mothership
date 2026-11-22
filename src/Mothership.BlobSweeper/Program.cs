using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Mothership.BlobStore;
using Mothership.BlobSweeper;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddOptions<RetentionOptions>()
    .Bind(builder.Configuration.GetSection(RetentionOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<RetentionOptions>, RetentionOptionsValidator>();

builder.Services.AddBlobSweeper(builder.Configuration);
builder.Services.AddHostedService<SweeperBackgroundService>();

var host = builder.Build();

await host.RunAsync();
