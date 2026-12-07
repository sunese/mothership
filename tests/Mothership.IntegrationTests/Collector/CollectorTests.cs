using System.Text.Json;
using MailKit;
using Mothership.Contracts;
using Mothership.Contracts.Events;

namespace Mothership.IntegrationTests.Collector;

/// <summary>
/// The collector process against GreenMail and a real broker. Each test has its own GreenMail and
/// account id, so the mail ids and checkpoints of the tests sharing the broker never overlap.
/// </summary>
public sealed class CollectorTests(KafkaFixture kafka) : IClassFixture<KafkaFixture>
{
    private sealed record Checkpoint(uint UidValidity, uint LastUid);

    private static readonly int FixtureCount = Directory.GetFiles(TestPaths.Fixtures, "*.eml").Length;

    private readonly string account = $"it{Guid.NewGuid():N}"[..16];

    private AppProcess StartCollector(string host, int port, IReadOnlyDictionary<string, string>? settings = null)
    {
        var environment = new Dictionary<string, string>
        {
            // Plain IMAP to GreenMail is allowed only in Development.
            ["DOTNET_ENVIRONMENT"] = "Development",
            ["ConnectionStrings__kafka"] = kafka.BootstrapServers,
            ["Imap__AccountId"] = account,
            ["Imap__Host"] = host,
            ["Imap__Port"] = port.ToString(),
            ["Imap__Username"] = GreenMail.User,
            ["Imap__Password"] = GreenMail.Password,
            ["Imap__PollingIntervalSeconds"] = "1",
            ["Imap__UseTls"] = "false",
        };
        foreach (var (key, value) in settings ?? new Dictionary<string, string>())
            environment[key] = value;
        return AppProcess.Start(TestPaths.CollectorDll, environment);
    }

    private AppProcess StartCollector(GreenMail greenMail, IReadOnlyDictionary<string, string>? settings = null) =>
        StartCollector(greenMail.Host, greenMail.Port, settings);

    private bool IsOurs(KafkaRecord record) => record.Key?.StartsWith($"{account}-", StringComparison.Ordinal) == true;

    private IReadOnlyList<KafkaRecord> OurEvents() => [.. kafka.ReadAll(Topics.MailEvents).Where(IsOurs)];

    private Task<IReadOnlyList<KafkaRecord>> WaitForEventsAsync(int count) =>
        kafka.WaitForAsync(Topics.MailEvents, IsOurs, count, $"{count} events for {account}");

    private Checkpoint? LatestCheckpoint() =>
        kafka.ReadAll(Topics.CollectorState).LastOrDefault(r => r.Key == account) is { Value: { } value }
            ? JsonSerializer.Deserialize<Checkpoint>(value, EventJson.Options)
            : null;

    private Task WaitForCheckpointAsync(uint lastUid) =>
        Eventually.UntilAsync(
            () => Task.FromResult(LatestCheckpoint()),
            checkpoint => checkpoint?.LastUid == lastUid,
            $"the checkpoint of {account} to reach UID {lastUid}");

    /// <summary>Waits a few polling intervals, so anything the collector would still append has been appended.</summary>
    private static Task SeveralPollsAsync() => Task.Delay(TimeSpan.FromSeconds(4), TestContext.Current.CancellationToken);

    [Fact]
    public async Task Collects_every_fixture_once_and_saves_a_checkpoint()
    {
        await using var greenMail = await GreenMail.StartAsync();
        var uidValidity = await greenMail.UidValidityAsync();
        await using var collector = StartCollector(greenMail);

        var records = await WaitForEventsAsync(FixtureCount);
        await WaitForCheckpointAsync((uint)FixtureCount);
        await SeveralPollsAsync();

        records = OurEvents();
        Assert.Equal(FixtureCount, records.Count);
        Assert.All(records, r => Assert.Equal(MailCollected.EventType, r.EventType));
        var events = records.Select(r => r.Event<MailCollected>()).ToList();
        Assert.Equal(
            Enumerable.Range(1, FixtureCount).Select(uid => $"{account}-{uidValidity}-{uid}"),
            events.Select(e => e.MailId));
        Assert.All(records, r => Assert.Equal(r.Key, r.Event<MailCollected>().MailId));
        Assert.All(records, r => Assert.Equal($"{r.Key}.collected", r.Headers[EventHeaders.EventId]));
        Assert.All(events, e => Assert.Equal($"{e.MailId}.collected", e.EventId));
        Assert.All(events, e => Assert.False(string.IsNullOrWhiteSpace(e.Body)));
        Assert.Equal(new Checkpoint(uidValidity, (uint)FixtureCount), LatestCheckpoint());
    }

    [Fact]
    public async Task Leaves_the_inbox_unchanged_and_issues_only_read_only_commands()
    {
        await using var greenMail = await GreenMail.StartAsync();
        await using var collector = StartCollector(greenMail);

        await WaitForEventsAsync(FixtureCount);
        await SeveralPollsAsync();

        var inbox = await greenMail.InboxAsync();
        Assert.Equal(FixtureCount, inbox.Count);
        Assert.All(inbox, flags => Assert.False(flags.HasFlag(MessageFlags.Seen)));

        // Includes the test's own connections, which only read as well.
        var commands = await greenMail.ImapCommandsAsync();
        Assert.Contains(commands, c => c.StartsWith("EXAMINE ", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(commands, c => c.Contains("BODY.PEEK[]", StringComparison.OrdinalIgnoreCase));
        Assert.All(commands, c => Assert.Contains(CommandName(c), ReadOnlyCommands));
        Assert.DoesNotContain(commands, c => c.Contains("BODY[", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>IMAP commands that cannot change a mailbox or a message (RFC 9051, section 6). SELECT is left out: EXAMINE is its read-only form.</summary>
    private static readonly string[] ReadOnlyCommands =
    [
        "CAPABILITY", "NOOP", "LOGOUT", "ID", "ENABLE", "NAMESPACE", "AUTHENTICATE", "LOGIN",
        "LIST", "STATUS", "EXAMINE", "SEARCH", "FETCH", "UID SEARCH", "UID FETCH",
    ];

    /// <summary>The command name of a logged command line, with <c>UID</c> joined to the command it prefixes.</summary>
    private static string CommandName(string command)
    {
        var words = command.Split(' ', 3);
        return (words[0].ToUpperInvariant() == "UID" && words.Length > 1 ? $"UID {words[1]}" : words[0]).ToUpperInvariant();
    }

    [Fact]
    public async Task Resumes_after_a_restart_and_collects_only_new_mail()
    {
        await using var greenMail = await GreenMail.StartAsync();
        await using (var collector = StartCollector(greenMail))
        {
            await WaitForEventsAsync(FixtureCount);
            await WaitForCheckpointAsync((uint)FixtureCount);
            await collector.KillAsync();
        }

        await greenMail.DeliverAsync("Arrived while the collector was down", "Hello again.");
        await using (StartCollector(greenMail))
        {
            await WaitForEventsAsync(FixtureCount + 1);
            await WaitForCheckpointAsync((uint)FixtureCount + 1);
            await SeveralPollsAsync();
        }

        var events = OurEvents().Select(r => r.Event<MailCollected>()).ToList();
        Assert.Equal(FixtureCount + 1, events.Count);
        Assert.Equal(events.Count, events.Select(e => e.MailId).Distinct().Count());
        Assert.Equal("Arrived while the collector was down", events[^1].Subject);
    }

    [Fact]
    public async Task Collects_unread_mail_under_new_ids_after_a_UIDVALIDITY_change()
    {
        await using var greenMail = await GreenMail.StartAsync();
        var uidValidity = await greenMail.UidValidityAsync();
        await greenMail.MarkSeenAsync("Dinner");
        // A checkpoint from before the mailbox was recreated.
        await kafka.ProduceAsync(Topics.CollectorState, account,
            JsonSerializer.Serialize(new Checkpoint(uidValidity - 1, 999), EventJson.Options), new Dictionary<string, string>());

        await using var collector = StartCollector(greenMail);
        await WaitForEventsAsync(FixtureCount - 1);
        await SeveralPollsAsync();

        var events = OurEvents().Select(r => r.Event<MailCollected>()).ToList();
        Assert.Equal(FixtureCount - 1, events.Count);
        Assert.All(events, e => Assert.Equal(uidValidity, e.UidValidity));
        Assert.DoesNotContain(events, e => e.Subject!.Contains("Dinner", StringComparison.Ordinal));
        Assert.Equal(new Checkpoint(uidValidity, events.Max(e => e.Uid)), LatestCheckpoint());
        Assert.Contains("UIDVALIDITY changed", collector.Output);
    }

    [Fact]
    public async Task Appends_MailSkipped_without_downloading_mail_over_the_size_limit()
    {
        await using var greenMail = await GreenMail.StartAsync();
        await using var collector = StartCollector(greenMail, new Dictionary<string, string> { ["Imap__MaxMessageBytes"] = "2000" });

        var records = await WaitForEventsAsync(FixtureCount);

        var skipped = records.Where(r => r.EventType == MailSkipped.EventType).Select(r => r.Event<MailSkipped>()).ToList();
        Assert.NotEmpty(skipped);
        Assert.Contains(records, r => r.EventType == MailCollected.EventType);
        Assert.All(skipped, s => Assert.Equal(MailSkipReason.TooLarge, s.Reason));
        Assert.All(skipped, s => Assert.True(s.SizeBytes > 2000));
        Assert.All(skipped, s => Assert.Equal($"{s.MailId}.skipped", s.EventId));
        Assert.All(skipped, s => Assert.False(string.IsNullOrWhiteSpace(s.Subject)));
    }

    [Fact]
    public async Task Stops_without_appending_when_the_server_is_unreachable()
    {
        await using var collector = StartCollector("127.0.0.1", ClosedPort());

        await collector.WaitForExitAsync();

        Assert.Empty(OurEvents());
    }

    [Fact]
    public async Task Completes_STARTTLS_with_the_pinned_certificate()
    {
        await using var imapServer = new StartTlsImapServer();
        await using var collector = StartCollector("127.0.0.1", imapServer.Port, new Dictionary<string, string>
        {
            ["Imap__UseTls"] = "true",
            ["Imap__CertificateFingerprint"] = imapServer.Fingerprint,
        });

        Assert.True(await imapServer.Handshake.WaitAsync(Eventually.DefaultTimeout, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Refuses_a_certificate_that_does_not_match_the_pin()
    {
        await using var imapServer = new StartTlsImapServer();
        await using var collector = StartCollector("127.0.0.1", imapServer.Port, new Dictionary<string, string>
        {
            ["Imap__UseTls"] = "true",
            ["Imap__CertificateFingerprint"] = new string('A', 64),
        });

        Assert.False(await imapServer.Handshake.WaitAsync(Eventually.DefaultTimeout, TestContext.Current.CancellationToken));
        await collector.WaitForExitAsync();
        Assert.Empty(OurEvents());
    }

    [Fact]
    public async Task Exits_without_connecting_when_no_credentials_are_set()
    {
        // A closed port: the collector would exit with an error if it tried to connect.
        await using var collector = AppProcess.Start(TestPaths.CollectorDll, new Dictionary<string, string>
        {
            ["DOTNET_ENVIRONMENT"] = "Production",
            ["ConnectionStrings__kafka"] = kafka.BootstrapServers,
            ["Imap__AccountId"] = account,
            ["Imap__Host"] = "127.0.0.1",
            ["Imap__Port"] = ClosedPort().ToString(),
            ["Imap__Username"] = "",
        });

        Assert.Equal(0, await collector.WaitForExitAsync());
        Assert.Contains("Mail is off", collector.Output);
        Assert.Empty(OurEvents());
    }

    /// <summary>A loopback port nothing listens on.</summary>
    private static int ClosedPort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        return ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    }
}
