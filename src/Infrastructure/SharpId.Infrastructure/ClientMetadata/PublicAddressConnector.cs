using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace SharpId.Infrastructure.ClientMetadata;

/// <summary>Opens connections to public addresses only, checking the very addresses it connects to.</summary>
internal static class PublicAddressConnector
{
    /// <summary>Looks up every address of a host.</summary>
    internal delegate Task<IPAddress[]> Resolve(string host, CancellationToken cancellationToken);

    /// <summary>Connects to one of the addresses, which are all it learns about the host.</summary>
    internal delegate ValueTask<Stream> Connect(IPAddress[] addresses, int port, CancellationToken cancellationToken);

    public static ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return ConnectAsync(context.DnsEndPoint, Dns.GetHostAddressesAsync, ConnectSocketAsync, cancellationToken);
    }

    internal static async ValueTask<Stream> ConnectAsync(
        DnsEndPoint endpoint, Resolve resolve, Connect connect, CancellationToken cancellationToken)
    {
        // The lookup itself may ignore the token, and the time limit covers it too.
        var addresses = await resolve(endpoint.Host, cancellationToken).WaitAsync(cancellationToken);

        // One special address among public ones is a sign of DNS rebinding, so then none is used.
        if (addresses.Any(SpecialUseAddresses.Contains))
        {
            throw new SpecialUseAddressException();
        }

        // Connecting by name would resolve again and could reach an address nobody checked.
        return await connect(addresses, endpoint.Port, cancellationToken);
    }

    private static async ValueTask<Stream> ConnectSocketAsync(IPAddress[] addresses, int port, CancellationToken cancellationToken)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };

        try
        {
            await socket.ConnectAsync(addresses, port, cancellationToken);

            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();

            throw;
        }
    }
}

/// <summary>Stops a connection to a host that resolves to a special-use address.</summary>
internal sealed class SpecialUseAddressException() : Exception("The host resolves to a special-use address.");
