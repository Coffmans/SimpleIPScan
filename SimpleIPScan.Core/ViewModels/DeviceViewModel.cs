using System.Net;
using SimpleIPScan.Core.History;
using SimpleIPScan.Core.Identification;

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

public sealed record DetailField(string Label, string Value);

/// <summary>One row of the device list: what a scan found, what is remembered, or both.</summary>
public sealed class DeviceViewModel : ObservableObject
{
    private static readonly string[] PropertyNames =
        typeof(DeviceViewModel).GetProperties().Select(property => property.Name).ToArray();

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

    public void Update(KnownDevice? known, DeviceState state) => Update(_result, known, state);

    public void Update(ScanResult? result, KnownDevice? known, DeviceState state)
    {
        _result = result;
        var nameChanged = known?.CustomName != Known?.CustomName;
        Known = known;
        State = state;
        OnEverythingChanged(nameChanged);
    }

    private void OnEverythingChanged(bool nameChanged)
    {
        foreach (var property in PropertyNames)
        {
            // Reporting this one needlessly would undo what the user is typing in the name box.
            if (nameChanged || property != nameof(CustomName))
            {
                OnPropertyChanged(property);
            }
        }
    }

    /// <summary>Adds what a closer look found out.</summary>
    public void AddDetails(DeviceDetails details)
    {
        _result = _result! with { Details = details };
        OnEverythingChanged(nameChanged: false);
    }

    public bool IsOnline => State is DeviceState.New or DeviceState.Online;

    public string StatusText => State switch
    {
        DeviceState.New => "New device",
        DeviceState.Online => "Online",
        DeviceState.Offline => "Offline",
        DeviceState.NameOnly => "DNS name only",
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

    private DeviceDetails? Details => _result?.Details?.FilledFrom(Known?.Details) ?? Known?.Details;

    public string Name => Known?.CustomName ?? HostName ?? Details?.Name ?? "";
    public string Type => Details?.Type ?? "";
    public string Model => Details?.Model ?? "";
    public IReadOnlyList<int> OpenPorts => Details?.OpenPorts ?? [];

    /// <summary>Where to look for the device's web page.</summary>
    public string WebAddress => Details?.WebAddress ?? $"http://{Address}/";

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

    public string Manufacturer
    {
        get
        {
            // A device with a made-up MAC address may still say who made it.
            var registered = _result?.Manufacturer ?? Known?.Manufacturer;
            return (registered is null or MacVendors.PrivateAddress ? Details?.Maker : null) ?? registered ?? "";
        }
    }

    public string FirstSeen => Known is null ? "" : $"{Known.FirstSeen.ToLocalTime():g}";
    public string LastSeen => Known is null ? "" : $"{Known.LastSeen.ToLocalTime():g}";

    /// <summary>Everything known about the device, for the details panel.</summary>
    public IReadOnlyList<DetailField> Fields
    {
        get
        {
            var hostName = HostName
                ?? (_result?.NameLookupFailed == true ? "Unknown: the DNS server did not answer" : null);
            var ping = State == DeviceState.NotChecked ? null
                : _result?.PingTime is null && IsOnline ? "No reply (found with ARP)"
                : Ping.Length > 0 ? Ping : "No reply";
            var mac = HasMacAddress ? MacAddress
                : IsOnline ? "Unknown: only available on your own subnet"
                : null;

            var fields = new (string Label, string? Value)[]
            {
                ("IP address", Address),
                ("Likely type", Type),
                ("Host name", hostName),
                ("Announced name", Details?.Name),
                ("Model", Details?.Model),
                ("Manufacturer", Manufacturer),
                ("MAC address", mac),
                ("Ping", ping),
                ("Web page", Details?.WebTitle),
                ("Open ports", string.Join("\n", OpenPorts.Select(KnownPorts.Describe))),
                ("Services", string.Join(", ", Details?.Services ?? [])),
            };
            return fields.Where(item => !string.IsNullOrEmpty(item.Value))
                .Select(item => new DetailField(item.Label, item.Value!)).ToList();
        }
    }

    public bool Contains(string text) =>
        new[] { Address, Name, HostName, Details?.Name, Type, Model, MacAddress, Manufacturer, Details?.WebTitle, StatusText }
            .Any(value => value?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true);
}
