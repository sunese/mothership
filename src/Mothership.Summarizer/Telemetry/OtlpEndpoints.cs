using Microsoft.Extensions.Configuration;
using Mothership.Summarizer.Network;

namespace Mothership.Summarizer.Telemetry;

/// <summary>Applies the local-network rule to the OTLP exporter endpoints.</summary>
/// <remarks>Variable names: https://opentelemetry.io/docs/specs/otel/protocol/exporter/</remarks>
public static class OtlpEndpoints
{
    public static readonly string[] Variables =
    [
        "OTEL_EXPORTER_OTLP_ENDPOINT",
        "OTEL_EXPORTER_OTLP_TRACES_ENDPOINT",
        "OTEL_EXPORTER_OTLP_METRICS_ENDPOINT",
        "OTEL_EXPORTER_OTLP_LOGS_ENDPOINT",
    ];

    /// <summary>The OTLP endpoints that are set, by variable name.</summary>
    public static IReadOnlyDictionary<string, string> Configured(IConfiguration configuration) =>
        Variables
            .Select(name => (Name: name, Value: configuration[name]))
            .Where(v => !string.IsNullOrWhiteSpace(v.Value))
            .ToDictionary(v => v.Name, v => v.Value!);

    /// <summary>Throws unless every endpoint is an absolute URL whose host resolves only to loopback or private addresses.</summary>
    public static async Task RequireLocalAsync(IReadOnlyDictionary<string, string> endpoints)
    {
        foreach (var (name, value) in endpoints)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
                throw new InvalidOperationException($"{name} must be an absolute URL.");
            if (!await LocalNetwork.ResolvesToLocalAsync(uri.DnsSafeHost, CancellationToken.None))
                throw new InvalidOperationException($"{name} host {uri.DnsSafeHost} must resolve only to loopback or private network addresses.");
        }
    }
}
