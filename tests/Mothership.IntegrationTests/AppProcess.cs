using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Mothership.IntegrationTests;

/// <summary>
/// Runs a built app (<c>dotnet App.dll</c>) as a separate process from its own output directory,
/// configured only by environment variables, as in Compose.
/// </summary>
public sealed class AppProcess : IAsyncDisposable
{
    private readonly Process process;
    private readonly string name;
    private readonly ConcurrentQueue<string> output = new();

    private AppProcess(Process process, string name)
    {
        this.process = process;
        this.name = name;
    }

    public static AppProcess Start(string dll, IReadOnlyDictionary<string, string> environment)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(dll),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(dll);
        // Settings that could leak in from the developer's shell.
        foreach (var inherited in start.Environment.Keys.Where(IsAppSetting).ToList())
            start.Environment.Remove(inherited);
        foreach (var (key, value) in environment)
            start.Environment[key] = value;

        var process = new Process { StartInfo = start };
        var app = new AppProcess(process, Path.GetFileNameWithoutExtension(dll));
        process.OutputDataReceived += (_, e) => app.Append(e.Data);
        process.ErrorDataReceived += (_, e) => app.Append(e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return app;
    }

    public bool HasExited => process.HasExited;

    /// <summary>Standard output and error so far.</summary>
    public string Output => string.Join('\n', output);

    /// <summary>Waits for the process to exit on its own and returns its exit code.</summary>
    public async Task<int> WaitForExitAsync(TimeSpan? timeout = null)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(timeout ?? Eventually.DefaultTimeout);
        try
        {
            await process.WaitForExitAsync(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"{name} did not exit. Output:\n{Output}");
        }
        return process.ExitCode;
    }

    /// <summary>
    /// Sends SIGTERM, as <c>docker stop</c> does, and waits for a graceful shutdown; kills the
    /// process if it takes longer than 10 seconds. A graceful stop lets a consumer leave its group,
    /// so the next consumer gets the partition at once instead of after the session timeout.
    /// </summary>
    public async Task StopAsync()
    {
        if (!process.HasExited)
            _ = Kill(process.Id, Sigterm);
        using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await process.WaitForExitAsync(grace.Token);
        }
        catch (OperationCanceledException)
        {
            await KillAsync();
        }
    }

    /// <summary>Kills the process, as a crash would.</summary>
    public async Task KillAsync()
    {
        if (!process.HasExited)
            process.Kill(entireProcessTree: true);
        await process.WaitForExitAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        TestContext.Current.TestOutputHelper?.WriteLine($"--- {name} output ---\n{Output}");
        process.Dispose();
    }

    private const int Sigterm = 15;

    /// <summary>POSIX <c>kill(2)</c>; .NET has no API to send SIGTERM to another process.</summary>
    [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static extern int Kill(int pid, int signal);

    private void Append(string? line)
    {
        if (line is not null)
            output.Enqueue(line);
    }

    private static bool IsAppSetting(string key) =>
        key is "DOTNET_ENVIRONMENT" or "ASPNETCORE_ENVIRONMENT"
        || key.StartsWith("OTEL_", StringComparison.Ordinal)
        || key.StartsWith("SENTRY_", StringComparison.Ordinal)
        || key.StartsWith("ConnectionStrings__", StringComparison.Ordinal)
        || key.StartsWith("Imap__", StringComparison.Ordinal)
        || key.StartsWith("Llm__", StringComparison.Ordinal)
        || key.StartsWith("Mail__", StringComparison.Ordinal)
        || key.StartsWith("Telemetry__", StringComparison.Ordinal);
}
