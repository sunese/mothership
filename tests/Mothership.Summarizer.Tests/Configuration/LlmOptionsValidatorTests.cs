using Microsoft.Extensions.Options;
using Mothership.Summarizer.Configuration;

namespace Mothership.Summarizer.Tests.Configuration;

public class LlmOptionsValidatorTests
{
    private static ValidateOptionsResult Validate(string endpoint) =>
        new LlmOptionsValidator().Validate(null, new LlmOptions
        {
            Endpoint = endpoint,
            Model = "qwen3.5:9b",
            DecisionModel = "pplx-decider-flash",
        });

    [Theory]
    [InlineData("http://localhost:11434")]
    [InlineData("http://192.168.1.20:11434/")]
    [InlineData("https://[::1]:11434")]
    [InlineData("http://8.8.8.8:11434")]
    [InlineData("https://ollama.example.com")]
    public void Http_and_https_endpoints_are_accepted(string endpoint) =>
        Assert.True(Validate(endpoint).Succeeded);

    [Theory]
    [InlineData("ftp://localhost:11434")]
    [InlineData("localhost:11434")]
    [InlineData("")]
    public void Malformed_endpoints_fail_startup(string endpoint) =>
        Assert.True(Validate(endpoint).Failed);

    [Fact]
    public void Models_are_required()
    {
        var result = new LlmOptionsValidator().Validate(null, new LlmOptions { Endpoint = "http://localhost:11434" });

        Assert.Contains("Llm:Model is required.", result.Failures!);
        Assert.Contains("Llm:DecisionModel is required.", result.Failures!);
    }
}
