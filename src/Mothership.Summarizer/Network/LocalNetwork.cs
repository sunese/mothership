using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace Mothership.Summarizer.Network;

/// <summary>
/// Restricts outbound connections to loopback and private network addresses, so mail data
/// cannot leave the local network through a misconfigured endpoint.
/// </summary>
/// <remarks>
/// <see cref="ConnectAsync"/> runs for every new connection, after DNS resolution, so a host
/// name that later resolves to a public address is refused too.
/// SocketsHttpHandler.ConnectCallback: https://learn.microsoft.com/dotnet/api/system.net.http.socketshttphandler.connectcallback
/// </remarks>
public static class LocalNetwork
{
    /// <summary>
    /// True for loopback (127.0.0.0/8, ::1), private IPv4 (10.0.0.0/8, 172.16.0.0/12,
    /// 192.168.0.0/16) and IPv6 unique local (fc00::/7) addresses.
    /// </summary>
    public static bool IsLocal(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        if (IPAddress.IsLoopback(address))
            return true;

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168);
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6 && address.IsIPv6UniqueLocal;
    }

    /// <summary>Resolves <paramref name="host"/> and reports whether every address is local.</summary>
    public static async Task<bool> ResolvesToLocalAsync(string host, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
        return addresses.Length > 0 && addresses.All(IsLocal);
    }

    /// <summary>Connects only if every address of the host is local. Use as <see cref="SocketsHttpHandler.ConnectCallback"/>.</summary>
    public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var endPoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endPoint.Host, cancellationToken);
        if (addresses.Length == 0 || !addresses.All(IsLocal))
            throw new HttpRequestException($"Refused to connect to {endPoint.Host}: it does not resolve only to loopback or private network addresses.");

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, endPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
