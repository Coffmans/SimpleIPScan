using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SimpleIPScan.Core;

/// <summary>
/// Finds devices with ARP, which even devices that ignore pings must answer.
/// It only works for addresses on this computer's own subnets, and only on Windows.
/// </summary>
public sealed class ArpProbe(IReadOnlyList<LocalSubnet> subnets) : IMacAddressProbe
{
    public Task<PhysicalAddress?> FindAsync(IPAddress address, CancellationToken cancellationToken)
    {
        var own = subnets.FirstOrDefault(subnet => subnet.Address.Equals(address));
        if (own is not null)
        {
            return Task.FromResult(own.MacAddress);
        }

        // Reserved addresses must be skipped: ARP "finds" the broadcast address.
        if (!OperatingSystem.IsWindows() || !subnets.Any(subnet => subnet.ContainsHost(address)))
        {
            return Task.FromResult<PhysicalAddress?>(null);
        }

        // SendARP blocks for seconds when nobody answers, so keep it off the thread pool.
        return Task.Factory.StartNew(
                () => OperatingSystem.IsWindows() ? Send(address) : null,
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default)
            .WaitAsync(cancellationToken);
    }

    [SupportedOSPlatform("windows")]
    private static PhysicalAddress? Send(IPAddress address)
    {
        var mac = new byte[6];
        var length = (uint)mac.Length;
        var destination = BitConverter.ToUInt32(address.GetAddressBytes());

        return SendARP(destination, 0, mac, ref length) == 0 && length == 6 && IsDeviceAddress(mac)
            ? new PhysicalAddress(mac)
            : null;
    }

    private static bool IsDeviceAddress(byte[] mac) =>
        (mac[0] & 1) == 0 && mac.Any(value => value != 0);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint SendARP(uint destIp, uint srcIp, [Out] byte[] macAddress, ref uint macAddressLength);
}
