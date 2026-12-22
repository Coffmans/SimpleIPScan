namespace SimpleIPScan.Core.ViewModels;

/// <summary>A scan result as text for display, with separate values to sort by.</summary>
public sealed class DeviceViewModel(ScanResult result)
{
    public HostStatus Status => result.Status;
    public bool IsOnline => Status == HostStatus.Online;

    public string Address { get; } = result.Address.ToString();
    public uint AddressSort { get; } = IpRange.ToUInt32(result.Address);

    public string StatusText => Status switch
    {
        HostStatus.Online => "Online",
        HostStatus.NameOnly => "Offline, name in DNS",
        _ => "Not found",
    };

    public string HostName => result.HostName ?? (result.NameLookupFailed ? "(lookup failed)" : "");

    /// <summary>The best short name for the device, used as a heading.</summary>
    public string Title => result.HostName ?? Address;

    public string Ping => result.PingTime is { } time
        ? time.TotalMilliseconds < 1 ? "< 1 ms" : $"{time.TotalMilliseconds:0} ms"
        : IsOnline ? "No reply" : "";

    /// <summary>Puts devices without a ping time after those that have one.</summary>
    public double PingSort => result.PingTime?.TotalMilliseconds ?? (IsOnline ? 1e9 : 2e9);

    public string MacAddress { get; } = result.MacAddress is { } mac ? MacVendors.Format(mac) : "";
    public bool HasMacAddress => MacAddress.Length > 0;
    public string Manufacturer => result.Manufacturer ?? "";

    public string HostNameDetail => result.HostName
        ?? (result.NameLookupFailed ? "Unknown: the DNS server did not answer" : "None in DNS");

    public string PingDetail => result.PingTime is null && IsOnline
        ? "No reply (found with ARP)"
        : Ping.Length > 0 ? Ping : "No reply";

    public string MacAddressDetail => HasMacAddress ? MacAddress
        : IsOnline ? "Unknown: only available on your own subnet"
        : "Unknown";

    public string ManufacturerDetail => Manufacturer.Length > 0 ? Manufacturer : "Unknown";

    public bool Contains(string text) =>
        new[] { Address, result.HostName, MacAddress, Manufacturer, StatusText }
            .Any(value => value?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true);
}
