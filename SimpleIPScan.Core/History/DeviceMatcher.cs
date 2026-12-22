using System.Net;

namespace SimpleIPScan.Core.History;

/// <summary>
/// Recognizes devices from earlier scans. The MAC address identifies a device, as its IP
/// address can change. The IP address is only used when a MAC address is missing.
/// </summary>
public sealed class DeviceMatcher
{
    private readonly Dictionary<string, KnownDevice> _byMac;
    private readonly ILookup<IPAddress, KnownDevice> _byAddress;

    public DeviceMatcher(IReadOnlyCollection<KnownDevice> devices)
    {
        _byMac = devices.Where(device => device.MacAddress is not null).ToDictionary(device => device.MacAddress!);
        _byAddress = devices.ToLookup(device => device.Address);
    }

    /// <param name="alreadyFound">Devices known to be at another address, which are not considered.</param>
    public KnownDevice? Find(ScanResult result, IReadOnlySet<long>? alreadyFound = null)
    {
        if (result.Status != HostStatus.Online)
        {
            return null;
        }

        var mac = result.MacAddress is { } address ? MacVendors.Format(address) : null;
        if (mac is not null && _byMac.TryGetValue(mac, out var device))
        {
            return device;
        }

        // With a new MAC address, this can only be a device whose MAC address was not known before.
        return _byAddress[result.Address]
            .Where(known => alreadyFound?.Contains(known.Id) != true)
            .Where(known => mac is null || known.MacAddress is null)
            .OrderByDescending(known => known.LastSeen)
            .FirstOrDefault();
    }
}
