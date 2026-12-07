using Microsoft.Extensions.Configuration;
using Mothership.Summarizer.Configuration;

namespace Mothership.Summarizer.Tests.Configuration;

public sealed class MailSwitchTests
{
    private static IConfiguration Configuration(string? value) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [MailSwitch.Key] = value })
            .Build();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("false")]
    [InlineData("False")]
    public void Missing_empty_or_false_is_off(string? value)
    {
        Assert.False(MailSwitch.IsOn(Configuration(value)));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("True")]
    public void True_is_on(string value)
    {
        Assert.True(MailSwitch.IsOn(Configuration(value)));
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("1")]
    [InlineData(" ")]
    public void Other_values_throw(string value)
    {
        var e = Assert.Throws<InvalidOperationException>(() => MailSwitch.IsOn(Configuration(value)));
        Assert.Contains("Mail__Enabled", e.Message);
    }
}
