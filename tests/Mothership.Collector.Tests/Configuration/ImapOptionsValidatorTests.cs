using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Mothership.Collector.Configuration;

namespace Mothership.Collector.Tests.Configuration;

public class ImapOptionsValidatorTests
{
    private static readonly ImapOptionsValidator Validator = new(new HostingEnvironment { EnvironmentName = Environments.Development });

    private static ImapOptions Options(string accountId) => new()
    {
        AccountId = accountId,
        Host = "localhost",
        Port = 3143,
        Username = "owner@localhost",
        Password = "not-a-secret",
        PollingIntervalSeconds = 30,
        UseTls = false,
    };

    [Theory]
    [InlineData("proton")]
    [InlineData("dev2")]
    public void Accepts_a_short_lowercase_account_id(string accountId) =>
        Assert.True(Validator.Validate(null, Options(accountId)).Succeeded);

    [Theory]
    [InlineData("")]
    [InlineData("Proton")]
    [InlineData("my-account")]
    [InlineData("owner@localhost")]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456")]
    public void Rejects_other_account_ids(string accountId) =>
        Assert.False(Validator.Validate(null, Options(accountId)).Succeeded);

    [Theory]
    [InlineData("secret\n")]
    [InlineData("secret\r")]
    [InlineData("secret ")]
    [InlineData(" secret")]
    [InlineData("secret\0")]
    public void Rejects_credentials_with_edge_whitespace_or_control_characters(string value)
    {
        var badPassword = Options("proton");
        badPassword.Password = value;
        var badUsername = Options("proton");
        badUsername.Username = value;

        Assert.False(Validator.Validate(null, badPassword).Succeeded);
        Assert.False(Validator.Validate(null, badUsername).Succeeded);
    }
}
