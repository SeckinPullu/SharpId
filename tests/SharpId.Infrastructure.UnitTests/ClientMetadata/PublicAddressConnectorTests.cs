using System.Net;
using SharpId.Infrastructure.ClientMetadata;

namespace SharpId.Infrastructure.UnitTests.ClientMetadata;

public sealed class PublicAddressConnectorTests
{
    private const string PublicAddress = "93.184.215.14";
    private const string OtherPublicAddress = "2606:2800:21f:cb07:6820:80da:af6b:8b2c";

    private readonly List<string> _resolved = [];
    private readonly List<(IPAddress[] Addresses, int Port)> _connected = [];

    [Fact]
    public async Task The_connection_goes_to_exactly_the_addresses_of_one_lookup()
    {
        await ConnectAsync(PublicAddress, OtherPublicAddress);

        Assert.Equal(["client.example.com"], _resolved);
        var (addresses, port) = Assert.Single(_connected);
        Assert.Equal([IPAddress.Parse(PublicAddress), IPAddress.Parse(OtherPublicAddress)], addresses);
        Assert.Equal(8443, port);
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData(PublicAddress, "10.0.0.1")]
    [InlineData("::1", PublicAddress)]
    [InlineData(PublicAddress, OtherPublicAddress, "::ffff:169.254.169.254")]
    public async Task One_special_address_refuses_the_host_without_connecting(params string[] addresses)
    {
        await Assert.ThrowsAsync<SpecialUseAddressException>(() => ConnectAsync(addresses));

        Assert.Single(_resolved);
        Assert.Empty(_connected);
    }

    private async Task ConnectAsync(params string[] addresses) =>
        await PublicAddressConnector.ConnectAsync(
            new DnsEndPoint("client.example.com", 8443),
            (host, _) =>
            {
                _resolved.Add(host);

                return Task.FromResult(addresses.Select(IPAddress.Parse).ToArray());
            },
            (checkedAddresses, port, _) =>
            {
                _connected.Add((checkedAddresses, port));

                return ValueTask.FromResult(Stream.Null);
            },
            TestContext.Current.CancellationToken);
}
