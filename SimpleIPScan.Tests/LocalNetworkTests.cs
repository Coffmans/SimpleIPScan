using System.Net;
using System.Net.NetworkInformation;
using SimpleIPScan.Core;

namespace SimpleIPScan.Tests;

public class LocalNetworkTests
{
    private static LocalSubnet Subnet(string address, int prefix, bool gateway = true) =>
        new(IPAddress.Parse(address), prefix, PhysicalAddress.Parse("00-00-00-12-34-56"),
            gateway ? IPAddress.Parse("192.168.1.1") : null);

    [Theory]
    [InlineData("192.168.1.20", 24, "192.168.1.1", "192.168.1.254")]
    [InlineData("192.168.5.20", 22, "192.168.4.1", "192.168.7.254")]
    [InlineData("10.20.30.40", 8, "10.20.30.1", "10.20.30.254")]
    [InlineData("10.0.0.5", 32, "10.0.0.5", "10.0.0.5")]
    public void Suggests_a_range(string address, int prefix, string start, string end)
    {
        var range = Subnet(address, prefix).SuggestedRange();
        Assert.Equal((start, end), (range.Start.ToString(), range.End.ToString()));
    }

    [Theory]
    [InlineData("192.168.1.1", true)]
    [InlineData("192.168.1.254", true)]
    [InlineData("192.168.1.0", false)]
    [InlineData("192.168.1.255", false)]
    [InlineData("192.168.2.1", false)]
    public void Knows_which_addresses_can_be_devices(string address, bool expected) =>
        Assert.Equal(expected, Subnet("192.168.1.20", 24).ContainsHost(IPAddress.Parse(address)));

    [Fact]
    public void Prefers_the_network_with_a_gateway()
    {
        var main = Subnet("192.168.1.20", 24);
        Assert.Same(main, LocalNetwork.FindPrimary([Subnet("172.17.0.1", 16, gateway: false), main]));
        Assert.Null(LocalNetwork.FindPrimary([]));
    }

    [Fact]
    public async Task This_computers_own_mac_address_is_known_without_arp()
    {
        var subnet = Subnet("192.168.1.20", 24);
        Assert.Equal(subnet.MacAddress, await new ArpProbe([subnet]).FindAsync(subnet.Address, default));
    }

    [Fact]
    public void Can_read_the_real_adapters() => Assert.NotNull(LocalNetwork.GetSubnets());
}
