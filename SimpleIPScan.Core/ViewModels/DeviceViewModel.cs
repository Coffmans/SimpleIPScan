using System.Net;
using SimpleIPScan.Core.History;

namespace SimpleIPScan.Core.ViewModels;

/// <remarks>The list sorts by this order.</remarks>
public enum DeviceState
{
    /// <summary>Online, and never seen before this scan.</summary>
    New,
    Online,

    /// <summary>Seen by an earlier scan, but it did not answer this one.</summary>
    Offline,

    /// <summary>Never seen, and nothing answered, but DNS has a name for the address.</summary>
    NameOnly,

    /// <summary>Seen by an earlier scan, and not scanned since the app started.</summary>
    NotChecked,

    /// <summary>Nothing is known to use this address.</summary>
    Unused,
}

/// <summary>One row of the device list: what a scan found, what is remembered, or both.</summary>
public sealed class DeviceViewModel : ObservableObject
{
    private readonly Action<DeviceViewModel, string?>? _rename;
    private ScanResult? _result;

    /// <param name="rename">Called when the user changes the device's name.</param>
    public DeviceViewModel(
        IPAddress address, ScanResult? result, KnownDevice? known, DeviceState state,
        Action<DeviceViewModel, string?>? rename = null)
    {
        IpAddress = address;
        Address = address.ToString();
        AddressSort = IpRange.ToUInt32(address);
        _result = result;
        Known = known;
        State = state;
        _rename = rename;
    }

    public IPAddress IpAddress { get; }
    public string Address { get; }
    public uint AddressSort { get; }
    public KnownDevice? Known { get; private set; }
    public DeviceState State { get; private set; }

    public void Update(KnownDevice? known, DeviceState state)
    {
        Known = known;
        State = state;
        OnPropertyChanged(string.Empty); // Everything
    }

    public bool IsOnline => State is DeviceState.New or DeviceState.Online;

    public string StatusText => State switch
    {
        DeviceState.New => "New device",
        DeviceState.Online => "Online",
        DeviceState.Offline => "Offline",
        DeviceState.NameOnly => "Offline, name in DNS",
        DeviceState.NotChecked => "Not checked yet",
        _ => "Not found",
    };

    public bool IsKnown => Known is not null;

    /// <summary>The user's name for the device. Setting it to nothing removes the name.</summary>
    public string CustomName
    {
        get => Known?.CustomName ?? "";
        set
        {
            var name = value.Trim() is { Length: > 0 } text ? text : null;
            if (Known is not null && name != Known.CustomName)
            {
                _rename?.Invoke(this, name);
            }

            OnPropertyChanged();
        }
    }

    private string? HostName => _result?.HostName ?? Known?.HostName;

    public string Name => Known?.CustomName ?? HostName ?? "";

    /// <summary>The best short name for the device, used as a heading.</summary>
    public string Title => Name.Length > 0 ? Name : Address;

    public string Ping => _result?.PingTime is { } time
        ? time.TotalMilliseconds < 1 ? "< 1 ms" : $"{time.TotalMilliseconds:0} ms"
        : IsOnline ? "No reply" : "";

    /// <summary>Puts devices without a ping time after those that have one.</summary>
    public double PingSort => _result?.PingTime?.TotalMilliseconds ?? (IsOnline ? 1e9 : 2e9);

    public string MacAddress =>
        (_result?.MacAddress is { } mac ? MacVendors.Format(mac) : null) ?? Known?.MacAddress ?? "";

    public bool HasMacAddress => MacAddress.Length > 0;
    public string Manufacturer => _result?.Manufacturer ?? Known?.Manufacturer ?? "";

    public string FirstSeen => Known is null ? "" : $"{Known.FirstSeen.ToLocalTime():g}";
    public string LastSeen => Known is null ? "" : $"{Known.LastSeen.ToLocalTime():g}";

    public string HostNameDetail => HostName
        ?? (_result?.NameLookupFailed == true ? "Unknown: the DNS server did not answer" : "None in DNS");

    public string PingDetail => State == DeviceState.NotChecked ? "Not checked yet"
        : _result?.PingTime is null && IsOnline ? "No reply (found with ARP)"
        : Ping.Length > 0 ? Ping : "No reply";

    public string MacAddressDetail => HasMacAddress ? MacAddress
        : IsOnline ? "Unknown: only available on your own subnet"
        : "Unknown";

    public string ManufacturerDetail => Manufacturer.Length > 0 ? Manufacturer : "Unknown";

    public bool Contains(string text) =>
        new[] { Address, Name, HostName, MacAddress, Manufacturer, StatusText }
            .Any(value => value?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true);
}
