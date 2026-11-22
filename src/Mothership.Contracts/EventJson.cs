using System.Text.Json;

namespace Mothership.Contracts;

/// <summary>
/// Serializer settings for the JSON wire format: camelCase property names. Unknown
/// properties are ignored on read.
/// </summary>
public static class EventJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web);

    public static string Serialize<TEvent>(TEvent @event) => JsonSerializer.Serialize(@event, Options);

    public static TEvent? Deserialize<TEvent>(string json) => JsonSerializer.Deserialize<TEvent>(json, Options);
}
