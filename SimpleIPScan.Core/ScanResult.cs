using System.Net;
using System.Net.NetworkInformation;
using SimpleIPScan.Core.Identification;

namespace SimpleIPScan.Core;

public enum HostStatus
{
    /// <summary>Nothing answered and the address has no DNS name.</summary>
    NotFound,

    /// <summary>DNS has a name for the address, but nothing answered.</summary>
    NameOnly,

    /// <summary>A device answered a ping or an ARP request.</summary>
    Online,
}

public sealed record ScanResult
{
    public required IPAddress Address { get; init; }
    public string? HostName { get; init; }

    /// <summary>The ping time, or null if the device did not answer a ping.</summary>
    public TimeSpan? PingTime { get; init; }

    /// <summary>Only available for devices on the same subnet as this computer.</summary>
    public PhysicalAddress? MacAddress { get; init; }

    public string? Manufacturer { get; init; }

    /// <summary>True if the DNS server failed to answer, as opposed to having no name.</summary>
    public bool NameLookupFailed { get; init; }

    /// <summary>Null if the device was not looked at more closely.</summary>
    public DeviceDetails? Details { get; init; }

    public HostStatus Status =>
        PingTime is not null || MacAddress is not null ? HostStatus.Online
        : HostName is not null ? HostStatus.NameOnly
        : HostStatus.NotFound;
}

public sealed record ScanSummary(
    int Scanned,
    int Online,
    int NameLookupFailures,
    TimeSpan Elapsed,
    bool Cancelled);
