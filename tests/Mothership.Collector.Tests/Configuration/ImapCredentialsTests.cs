using Microsoft.Extensions.Configuration;
using Mothership.Collector.Configuration;

namespace Mothership.Collector.Tests.Configuration;

public sealed class ImapCredentialsTests
{
    private static IConfiguration Configuration(string? username, string? password) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Imap:Username"] = username,
                ["Imap:Password"] = password,
            })
            .Build();

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Missing_or_empty_credentials_turn_mail_off(string? username, string? password)
    {
        Assert.False(ImapCredentials.AreConfigured(Configuration(username, password)));
    }

    [Theory]
    [InlineData("owner", "secret")]
    [InlineData("owner", null)]
    [InlineData(null, "secret")]
    [InlineData(" ", null)]
    public void Any_credential_turns_mail_on(string? username, string? password)
    {
        Assert.True(ImapCredentials.AreConfigured(Configuration(username, password)));
    }
}
