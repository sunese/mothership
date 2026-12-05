using System.Reflection;

namespace Mothership.IntegrationTests;

/// <summary>Paths set at build time in the project file, and files copied to the test output.</summary>
internal static class TestPaths
{
    public static string CollectorDll { get; } = Metadata("CollectorDll");

    public static string SummarizerDll { get; } = Metadata("SummarizerDll");

    /// <summary><c>deploy/kafka-init/create-topics.sh</c>.</summary>
    public static string CreateTopicsScript { get; } = Path.Combine(AppContext.BaseDirectory, "kafka-init", "create-topics.sh");

    /// <summary>The dev fixtures from <c>dev/greenmail-data/owner@localhost/INBOX</c>.</summary>
    public static string Fixtures { get; } = Path.Combine(AppContext.BaseDirectory, "fixtures");

    private static string Metadata(string key) =>
        typeof(TestPaths).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == key).Value
            ?? throw new InvalidOperationException($"Assembly metadata {key} is empty.");
}
