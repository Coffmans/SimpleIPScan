using System.Net;
using System.Net.NetworkInformation;
using SimpleIPScan.Core;
using SimpleIPScan.Core.Identification;

namespace SimpleIPScan.Tests;

/// <summary>A made-up network, so that tests never touch a real one.</summary>
internal sealed class FakeNetwork : IPingProbe, IMacAddressProbe, IHostNameProbe
{
    public Func<string, CancellationToken, Task<TimeSpan?>> Ping = (_, _) => Task.FromResult<TimeSpan?>(null);
    public Func<string, PhysicalAddress?> Mac = _ => null;
    public Func<string, HostNameResult> Name = _ => new HostNameResult(null);

    public Task<TimeSpan?> PingAsync(IPAddress address, CancellationToken token) => Ping(address.ToString(), token);

    Task<PhysicalAddress?> IMacAddressProbe.FindAsync(IPAddress address, CancellationToken token) =>
        Task.FromResult(Mac(address.ToString()));

    Task<HostNameResult> IHostNameProbe.FindAsync(IPAddress address, CancellationToken token) =>
        Task.FromResult(Name(address.ToString()));
}

internal sealed class FakeIdentifier(Func<string, CancellationToken, Task<DeviceDetails>> identify) : IDeviceIdentifier
{
    public async Task IdentifyAsync(
        IReadOnlyCollection<ScanResult> devices, Action<IPAddress, DeviceDetails> onDetails, CancellationToken token)
    {
        foreach (var device in devices)
        {
            try
            {
                onDetails(device.Address, await identify(device.Address.ToString(), token));
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
