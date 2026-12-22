using System.Net;
using System.Net.NetworkInformation;

namespace SimpleIPScan.Core;

public interface IPingProbe
{
    /// <summary>Returns the round-trip time, or null if there was no reply.</summary>
    Task<TimeSpan?> PingAsync(IPAddress address, CancellationToken cancellationToken);
}

public interface IMacAddressProbe
{
    /// <summary>Returns the device's MAC address, or null if it is absent or on another subnet.</summary>
    Task<PhysicalAddress?> FindAsync(IPAddress address, CancellationToken cancellationToken);
}

public interface IHostNameProbe
{
    Task<HostNameResult> FindAsync(IPAddress address, CancellationToken cancellationToken);
}

/// <param name="Name">The host name, or null if there is none.</param>
/// <param name="Failed">True if the lookup itself failed, so the name is unknown.</param>
public readonly record struct HostNameResult(string? Name, bool Failed = false);
