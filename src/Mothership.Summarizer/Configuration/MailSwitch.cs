using Microsoft.Extensions.Configuration;

namespace Mothership.Summarizer.Configuration;

public static class MailSwitch
{
    public const string Key = "Mail:Enabled";

    /// <summary>
    /// Reads <c>Mail__Enabled</c>: <c>true</c> turns mail on; missing, empty or <c>false</c> leaves
    /// it off. Any other value throws, so a typo fails startup instead of silently turning mail off.
    /// </summary>
    public static bool IsOn(IConfiguration configuration)
    {
        var value = configuration[Key];
        if (string.IsNullOrEmpty(value))
            return false;
        if (bool.TryParse(value, out var on))
            return on;
        throw new InvalidOperationException($"Mail__Enabled must be true, false or empty, not '{value}'.");
    }
}
