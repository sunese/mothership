using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Search;
using MailKit.Security;
using MimeKit;

namespace Mothership.IntegrationTests;

/// <summary>
/// GreenMail with the dev fixtures preloaded into <see cref="User"/>'s inbox, as in the AppHost.
/// Logs every IMAP command it receives.
/// </summary>
/// <remarks>GreenMail standalone: https://greenmail-mail-test.github.io/greenmail/#deploy_docker_standalone</remarks>
public sealed class GreenMail : IAsyncDisposable
{
    public const string Image = "greenmail/standalone:2.1.15";
    public const string User = "owner@localhost";
    public const string Password = "greenmail-test-not-a-secret";

    private const int ImapPort = 3143;
    private const int SmtpPort = 3025;

    private readonly IContainer container;

    private GreenMail(IContainer container) => this.container = container;

    public string Host => container.Hostname;

    public int Port => container.GetMappedPublicPort(ImapPort);

    /// <summary>Starts GreenMail and waits until the fixtures are in the inbox.</summary>
    public static async Task<GreenMail> StartAsync()
    {
        var container = new ContainerBuilder(Image)
            .WithEnvironment("GREENMAIL_OPTS", string.Join(' ',
                "-Dgreenmail.setup.test.all",
                "-Dgreenmail.hostname=0.0.0.0",
                "-Dgreenmail.auth.disabled",
                "-Dgreenmail.verbose",
                "-Dgreenmail.preload.dir=/greenmail-preload"))
            .WithResourceMapping(DirectoryPath.Of(TestPaths.Fixtures), DirectoryPath.Of($"/greenmail-preload/{User}/INBOX"))
            .WithPortBinding(ImapPort, true)
            .WithPortBinding(SmtpPort, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(ImapPort))
            .Build();
        await container.StartAsync();

        var greenMail = new GreenMail(container);
        var fixtures = Directory.GetFiles(TestPaths.Fixtures, "*.eml").Length;
        await Eventually.UntilAsync(async () => (await greenMail.InboxAsync()).Count, count => count == fixtures, "the preloaded fixtures");
        return greenMail;
    }

    public ValueTask DisposeAsync() => container.DisposeAsync();

    /// <summary>The flags of every mail in the inbox, read with a separate read-only connection.</summary>
    public async Task<IReadOnlyList<MessageFlags>> InboxAsync()
    {
        using var client = await ConnectAsync();
        var inbox = client.Inbox;
        await inbox.OpenAsync(FolderAccess.ReadOnly, TestContext.Current.CancellationToken);
        if (inbox.Count == 0)
            return [];
        var summaries = await inbox.FetchAsync(0, -1, MessageSummaryItems.Flags, TestContext.Current.CancellationToken);
        await client.DisconnectAsync(true, TestContext.Current.CancellationToken);
        return [.. summaries.Select(s => s.Flags ?? MessageFlags.None)];
    }

    public async Task<uint> UidValidityAsync()
    {
        using var client = await ConnectAsync();
        await client.Inbox.OpenAsync(FolderAccess.ReadOnly, TestContext.Current.CancellationToken);
        return client.Inbox.UidValidity;
    }

    /// <summary>Marks the mail with <paramref name="subject"/> as read, as the owner's mail client would.</summary>
    public async Task MarkSeenAsync(string subject)
    {
        using var client = await ConnectAsync();
        await client.Inbox.OpenAsync(FolderAccess.ReadWrite, TestContext.Current.CancellationToken);
        var uids = await client.Inbox.SearchAsync(SearchQuery.SubjectContains(subject), TestContext.Current.CancellationToken);
        await client.Inbox.AddFlagsAsync(Assert.Single(uids), MessageFlags.Seen, silent: true, TestContext.Current.CancellationToken);
        await client.DisconnectAsync(true, TestContext.Current.CancellationToken);
    }

    /// <summary>Delivers a new mail to <see cref="User"/> over SMTP.</summary>
    public async Task DeliverAsync(string subject, string body)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse("sender@example.com"));
        message.To.Add(MailboxAddress.Parse(User));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };

        using var client = new SmtpClient();
        await client.ConnectAsync(Host, container.GetMappedPublicPort(SmtpPort), SecureSocketOptions.None, TestContext.Current.CancellationToken);
        await client.SendAsync(message, TestContext.Current.CancellationToken);
        await client.DisconnectAsync(true, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// The commands clients sent, without their tags, from the lines GreenMail logs as
    /// <c>C: &lt;tag&gt; &lt;command&gt;\r\n</c>. Only meaningful when no SMTP client has connected.
    /// </summary>
    public async Task<IReadOnlyList<string>> ImapCommandsAsync()
    {
        var (stdout, stderr) = await container.GetLogsAsync(ct: TestContext.Current.CancellationToken);
        return
        [
            .. (stdout + stderr).Split('\n')
                .Select(line => line.Split("| C: ", 2))
                .Where(parts => parts.Length == 2)
                .Select(parts => parts[1].Trim().Replace(@"\r\n", "", StringComparison.Ordinal))
                .Select(line => line.Split(' ', 2))
                .Where(parts => parts.Length == 2)
                .Select(parts => parts[1]),
        ];
    }

    private async Task<ImapClient> ConnectAsync()
    {
        var client = new ImapClient();
        await client.ConnectAsync(Host, Port, SecureSocketOptions.None, TestContext.Current.CancellationToken);
        await client.AuthenticateAsync(User, Password, TestContext.Current.CancellationToken);
        return client;
    }
}
