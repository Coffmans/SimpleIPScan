using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace SimpleIPScan.Core;

/// <summary>One IPv4 address of this computer and the subnet it belongs to.</summary>
public sealed record LocalSubnet(IPAddress Address, int PrefixLength, PhysicalAddress? MacAddress, IPAddress? Gateway)
{
    public bool HasGateway => Gateway is not null;

    private uint Mask => PrefixLength == 0 ? 0 : uint.MaxValue << (32 - PrefixLength);
    private uint First => IpRange.ToUInt32(Address) & Mask;
    private uint Last => First | ~Mask;

    /// <summary>True if the address is one a device on this subnet could use.</summary>
    public bool ContainsHost(IPAddress address)
    {
        var value = IpRange.ToUInt32(address);
        if (value < First || value > Last)
        {
            return false;
        }

        // The first and last addresses are reserved, except on point-to-point links.
        return PrefixLength >= 31 || (value != First && value != Last);
    }

    /// <summary>
    /// The usable addresses on this subnet. For networks larger than /22 this is
    /// only the /24 block around this computer, to keep the default scan short.
    /// </summary>
    public (IPAddress Start, IPAddress End) SuggestedRange()
    {
        var subnet = PrefixLength < 22 ? this with { PrefixLength = 24 } : this;
        return subnet.PrefixLength >= 31
            ? (IpRange.FromUInt32(subnet.First), IpRange.FromUInt32(subnet.Last))
            : (IpRange.FromUInt32(subnet.First + 1), IpRange.FromUInt32(subnet.Last - 1));
    }
}

public static class LocalNetwork
{
    public static IReadOnlyList<LocalSubnet> GetSubnets()
    {
        var subnets = new List<LocalSubnet>();

        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up ||
                adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            var properties = adapter.GetIPProperties();
            var gateway = properties.GatewayAddresses.Select(gateway => gateway.Address).FirstOrDefault(address =>
                address.AddressFamily == AddressFamily.InterNetwork && !address.Equals(IPAddress.Any));
            var mac = adapter.GetPhysicalAddress();

            foreach (var unicast in properties.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    subnets.Add(new LocalSubnet(
                        unicast.Address,
                        unicast.PrefixLength,
                        mac.GetAddressBytes().Length == 6 ? mac : null,
                        gateway));
                }
            }
        }

        return subnets;
    }

    /// <summary>The subnet most likely to be the user's main network, or null if there is none.</summary>
    public static LocalSubnet? FindPrimary(IEnumerable<LocalSubnet> subnets) =>
        subnets.FirstOrDefault(subnet => subnet.HasGateway);
}
