using Microsoft.Extensions.Configuration;

namespace Mothership.Collector.Configuration;

public static class ImapCredentials
{
    /// <summary>
    /// True when <c>Imap__Username</c> or <c>Imap__Password</c> has a value. When both are missing
    /// or empty, mail is off. When only one is set, <see cref="ImapOptionsValidator"/> fails startup.
    /// </summary>
    public static bool AreConfigured(IConfiguration configuration) =>
        !string.IsNullOrEmpty(configuration["Imap:Username"])
        || !string.IsNullOrEmpty(configuration["Imap:Password"]);
}
