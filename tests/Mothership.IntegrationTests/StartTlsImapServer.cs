using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Mothership.IntegrationTests;

/// <summary>
/// Just enough of an IMAP server to offer STARTTLS with a self-signed certificate, as Proton
/// Bridge does, and report whether the client completed the TLS handshake. GreenMail offers no
/// STARTTLS on IMAP.
/// </summary>
/// <remarks>STARTTLS: RFC 9051, section 6.2.1.</remarks>
public sealed class StartTlsImapServer : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly X509Certificate2 certificate = CreateCertificate();
    private readonly TaskCompletionSource<bool> handshake = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource stopping = new();
    private readonly Task serving;

    public StartTlsImapServer()
    {
        listener.Start();
        serving = ServeAsync();
    }

    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    /// <summary>SHA-256 fingerprint of the server certificate, in the form <c>Imap__CertificateFingerprint</c> takes.</summary>
    public string Fingerprint => certificate.GetCertHashString(HashAlgorithmName.SHA256);

    /// <summary>Completes with true when a client finished the TLS handshake, or false when it aborted it.</summary>
    public Task<bool> Handshake => handshake.Task;

    public async ValueTask DisposeAsync()
    {
        await stopping.CancelAsync();
        listener.Stop();
        try
        {
            await serving;
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
        {
        }
        certificate.Dispose();
        stopping.Dispose();
    }

    private async Task ServeAsync()
    {
        using var client = await listener.AcceptTcpClientAsync(stopping.Token);
        var stream = client.GetStream();
        await WriteAsync(stream, "* OK [CAPABILITY IMAP4rev1 STARTTLS LOGINDISABLED] Fake Bridge ready");
        while (await ReadLineAsync(stream) is { } line)
        {
            var parts = line.Split(' ', 2);
            var (tag, command) = (parts[0], parts.Length > 1 ? parts[1].ToUpperInvariant() : "");
            if (command == "CAPABILITY")
            {
                await WriteAsync(stream, "* CAPABILITY IMAP4rev1 STARTTLS LOGINDISABLED");
                await WriteAsync(stream, $"{tag} OK CAPABILITY completed");
            }
            else if (command == "STARTTLS")
            {
                await WriteAsync(stream, $"{tag} OK Begin TLS negotiation now");
                await using var tls = new SslStream(stream, leaveInnerStreamOpen: true);
                try
                {
                    await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, stopping.Token);
                    handshake.TrySetResult(true);
                }
                catch (Exception e) when (e is IOException or System.Security.Authentication.AuthenticationException)
                {
                    handshake.TrySetResult(false);
                }
                return;
            }
            else
            {
                await WriteAsync(stream, $"{tag} BAD Only STARTTLS is supported");
            }
        }
        handshake.TrySetResult(false);
    }

    private async Task WriteAsync(NetworkStream stream, string line) =>
        await stream.WriteAsync(Encoding.ASCII.GetBytes(line + "\r\n"), stopping.Token);

    /// <summary>Reads one line byte by byte, so nothing after it (the TLS handshake) is consumed.</summary>
    private async Task<string?> ReadLineAsync(NetworkStream stream)
    {
        var line = new StringBuilder();
        var buffer = new byte[1];
        while (await stream.ReadAsync(buffer, stopping.Token) == 1)
        {
            if (buffer[0] == '\n')
                return line.ToString().TrimEnd('\r');
            line.Append((char)buffer[0]);
        }
        return null;
    }

    private static X509Certificate2 CreateCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        // SslStream on macOS cannot serve a certificate with an ephemeral key; a PKCS#12 round trip gives it a persisted one.
        return X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pkcs12), null);
    }
}
