using Microsoft.Extensions.Configuration;
using Mothership.Collector.Configuration;

namespace Mothership.Collector.Tests.Configuration;

public class ImapOptionsBindingTests
{
    private static ImapOptions? Bind(string since) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Since"] = since })
        .Build()
        .Get<ImapOptions>();

    [Fact]
    public void Binds_a_since_date() =>
        Assert.Equal(new DateOnly(2026, 12, 1), Bind("2026-12-01")!.Since);

    [Fact]
    public void Treats_an_empty_since_date_as_no_limit() =>
        Assert.Null(Bind("")!.Since);

    [Theory]
    [InlineData("yesterday")]
    [InlineData("2026-13-01")]
    public void Fails_on_a_since_date_that_is_not_a_date(string since) =>
        Assert.Throws<InvalidOperationException>(() => Bind(since));
}
