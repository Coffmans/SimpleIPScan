using System.Net;
using SimpleIPScan.Core.Identification;

namespace SimpleIPScan.Core.History;

/// <summary>A device found by an earlier scan.</summary>
public sealed record KnownDevice
{
    public required long Id { get; init; }

    /// <summary>Null if the device has only been seen from another subnet.</summary>
    public string? MacAddress { get; init; }

    public required IPAddress Address { get; init; }
    public string? HostName { get; init; }
    public string? Manufacturer { get; init; }

    public DeviceDetails? Details { get; init; }

    /// <summary>The name the user gave the device.</summary>
    public string? CustomName { get; init; }

    public required DateTimeOffset FirstSeen { get; init; }
    public required DateTimeOffset LastSeen { get; init; }

    /// <summary>Whether the device answered the last scan that covered it.</summary>
    public required bool IsOnline { get; init; }
}

/// <remarks>These numbers are stored in the history file, so do not change them.</remarks>
public enum ChangeKind
{
    NewDevice = 1,
    CameOnline = 2,
    WentOffline = 3,
    AddressChanged = 4,
    HostNameChanged = 5,
}

/// <param name="DeviceName">The device's current name, or its address if it has none.</param>
public sealed record DeviceChange(
    DateTimeOffset Time, ChangeKind Kind, long DeviceId, string DeviceName, string Address, string Details);

public sealed record RecordedScan
{
    /// <summary>True if there was nothing to compare with, so no changes are reported.</summary>
    public required bool IsFirstScan { get; init; }

    /// <summary>The device at each address that answered.</summary>
    public required IReadOnlyDictionary<IPAddress, KnownDevice> Online { get; init; }

    /// <summary>Known devices that should be in the scanned range but did not answer.</summary>
    public required IReadOnlyList<KnownDevice> Offline { get; init; }

    public required IReadOnlyDictionary<ChangeKind, int> ChangeCounts { get; init; }

    public required IReadOnlySet<long> NewDeviceIds { get; init; }
}
