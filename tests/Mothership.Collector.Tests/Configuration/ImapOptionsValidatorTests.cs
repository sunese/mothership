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
}
