using System.Net;
using Microsoft.Extensions.Options;
using Mothership.Summarizer.Configuration;
using Mothership.Summarizer.Network;

namespace Mothership.Summarizer.Tests.Network;

public class LocalNetworkTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.1.2.3")]
    [InlineData("::1")]
    [InlineData("10.0.0.5")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.20")]
    [InlineData("fd12:3456:789a::1")]
    [InlineData("::ffff:192.168.1.20")]
    public void Loopback_and_private_addresses_are_local(string address) =>
        Assert.True(LocalNetwork.IsLocal(IPAddress.Parse(address)));

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("172.15.0.1")]
    [InlineData("172.32.0.1")]
    [InlineData("192.169.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")]
    [InlineData("2606:4700::1111")]
    [InlineData("fe80::1")]
    [InlineData("::ffff:8.8.8.8")]
    public void Public_and_link_local_addresses_are_not_local(string address) =>
        Assert.False(LocalNetwork.IsLocal(IPAddress.Parse(address)));

    [Fact]
    public async Task Connecting_to_a_public_address_is_refused_before_any_connection()
    {
        using var http = new HttpClient(new SocketsHttpHandler { ConnectCallback = LocalNetwork.ConnectAsync });

        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            http.GetAsync("http://8.8.8.8:11434/", TestContext.Current.CancellationToken));

        Assert.Contains("Refused to connect to 8.8.8.8", error.ToString());
    }

    private static ValidateOptionsResult Validate(string endpoint) =>
        new LlmOptionsValidator().Validate(null, new LlmOptions
        {
            Endpoint = endpoint,
            Model = "qwen3.5:9b",
            DecisionModel = "pplx-decider-flash",
        });

    [Theory]
    [InlineData("http://localhost:11434")]
    [InlineData("http://127.0.0.1:11434")]
    [InlineData("http://192.168.1.20:11434/")]
    [InlineData("https://[::1]:11434")]
    public void Local_endpoints_are_accepted(string endpoint) =>
        Assert.True(Validate(endpoint).Succeeded);

    [Theory]
    [InlineData("http://8.8.8.8:11434")]
    [InlineData("https://[2606:4700::1111]")]
    [InlineData("ftp://localhost:11434")]
    [InlineData("localhost:11434")]
    [InlineData("")]
    public void Public_or_malformed_endpoints_fail_startup(string endpoint) =>
        Assert.True(Validate(endpoint).Failed);

    [Fact]
    public void Models_are_required()
    {
        var result = new LlmOptionsValidator().Validate(null, new LlmOptions { Endpoint = "http://localhost:11434" });

        Assert.Contains("Llm:Model is required.", result.Failures!);
        Assert.Contains("Llm:DecisionModel is required.", result.Failures!);
    }
}
