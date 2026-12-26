using System.Net;
using System.Net.Sockets;

namespace SharpId.Infrastructure.ClientMetadata;

/// <summary>Tells public addresses from the ranges IANA registers for special use (RFC 6890).</summary>
internal static class SpecialUseAddresses
{
    private const int IPv4Bytes = 4;

    private static readonly IPNetwork[] SpecialIPv4 =
    [
        IPNetwork.Parse("0.0.0.0/8"), // this network
        IPNetwork.Parse("10.0.0.0/8"), // private use
        IPNetwork.Parse("100.64.0.0/10"), // carrier-grade NAT
        IPNetwork.Parse("127.0.0.0/8"), // loopback
        IPNetwork.Parse("169.254.0.0/16"), // link-local, with cloud metadata services
        IPNetwork.Parse("172.16.0.0/12"), // private use
        IPNetwork.Parse("192.0.0.0/24"), // IETF protocol assignments
        IPNetwork.Parse("192.0.2.0/24"), // documentation
        IPNetwork.Parse("192.31.196.0/24"), // AS112
        IPNetwork.Parse("192.52.193.0/24"), // automatic multicast tunneling
        IPNetwork.Parse("192.88.99.0/24"), // 6to4 relay anycast
        IPNetwork.Parse("192.168.0.0/16"), // private use
        IPNetwork.Parse("192.175.48.0/24"), // AS112
        IPNetwork.Parse("198.18.0.0/15"), // benchmarking
        IPNetwork.Parse("198.51.100.0/24"), // documentation
        IPNetwork.Parse("203.0.113.0/24"), // documentation
        IPNetwork.Parse("224.0.0.0/4"), // multicast
        IPNetwork.Parse("240.0.0.0/4"), // reserved, and the broadcast address
    ];

    // IANA hands out public IPv6 addresses from here alone, so every other range is special without being listed.
    private static readonly IPNetwork GlobalUnicast = IPNetwork.Parse("2000::/3");

    private static readonly IPNetwork[] SpecialGlobalUnicast =
    [
        IPNetwork.Parse("2001::/23"), // IETF protocol assignments, with Teredo and benchmarking
        IPNetwork.Parse("2001:db8::/32"), // documentation
        IPNetwork.Parse("2002::/16"), // 6to4, which can wrap any IPv4 address
        IPNetwork.Parse("2620:4f:8000::/48"), // AS112
        IPNetwork.Parse("3fff::/20"), // documentation
    ];

    private static readonly IPNetwork Nat64 = IPNetwork.Parse("64:ff9b::/96");

    /// <summary>True unless the address, or the IPv4 address it wraps, belongs to a public host.</summary>
    public static bool Contains(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return SpecialIPv4.Any(network => network.Contains(address));
        }

        // On an IPv6-only network DNS64 wraps public IPv4 hosts this way, so the wrapped address decides.
        if (Nat64.Contains(address))
        {
            return Contains(new IPAddress(address.GetAddressBytes()[^IPv4Bytes..]));
        }

        return !GlobalUnicast.Contains(address) || SpecialGlobalUnicast.Any(network => network.Contains(address));
    }
}
