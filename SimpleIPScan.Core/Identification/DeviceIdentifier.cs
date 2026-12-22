using System.Net;

namespace SimpleIPScan.Core.Identification;

public interface IDeviceIdentifier
{
    /// <summary>Takes a closer look at devices that are online.</summary>
    /// <param name="onDetails">Called once per finished device, from several threads at once.</param>
    /// <remarks>Cancelling is not an error: it ends early, without details for the remaining devices.</remarks>
    Task IdentifyAsync(
        IReadOnlyCollection<ScanResult> devices,
        Action<IPAddress, DeviceDetails> onDetails,
        CancellationToken cancellationToken);
}

public sealed class DeviceIdentifier(IReadOnlyList<LocalSubnet> subnets) : IDeviceIdentifier
{
    private const int MaxParallel = 16;

    private readonly PortProbe _ports = new();
    private readonly NetBiosProbe _netBios = new();

    /// <summary>Creates an identifier for the networks this computer is connected to right now.</summary>
    public static DeviceIdentifier CreateDefault() => new(LocalNetwork.GetSubnets());

    public async Task IdentifyAsync(
        IReadOnlyCollection<ScanResult> devices,
        Action<IPAddress, DeviceDetails> onDetails,
        CancellationToken cancellationToken)
    {
        // Announcements only reach the computer's own networks, and all devices there answer at once.
        var adapters = subnets
            .Where(subnet => devices.Any(device => subnet.ContainsHost(device.Address)))
            .Select(subnet => subnet.Address)
            .ToList();
        var mdns = Task.WhenAll(adapters.Select(adapter => MdnsProbe.FindAsync(adapter, cancellationToken)));
        var ssdp = Task.WhenAll(adapters.Select(adapter => SsdpProbe.FindAsync(adapter, cancellationToken)));

        using var web = new WebProbe();
        try
        {
            await Parallel.ForEachAsync(
                devices,
                new ParallelOptions { MaxDegreeOfParallelism = MaxParallel, CancellationToken = cancellationToken },
                async (device, token) =>
                {
                    try
                    {
                        var details = await IdentifyAsync(device, web, mdns, ssdp, token).ConfigureAwait(false);
                        onDetails(device.Address, details);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        // Caught here for the same reason as in NetworkScanner.
                    }
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task<DeviceDetails> IdentifyAsync(
        ScanResult device,
        WebProbe web,
        Task<IReadOnlyDictionary<IPAddress, MdnsInfo>[]> allMdns,
        Task<ILookup<IPAddress, string>[]> allSsdp,
        CancellationToken cancellationToken)
    {
        var address = device.Address;
        var netBiosName = _netBios.FindNameAsync(address, cancellationToken);
        var ports = await _ports.FindOpenAsync(address, cancellationToken).ConfigureAwait(false);
        var page = await web.FindPageAsync(address, ports, cancellationToken).ConfigureAwait(false);

        var mdns = (await allMdns.ConfigureAwait(false)).Select(found => found.GetValueOrDefault(address)).FirstOrDefault(info => info is not null);

        UpnpDescription? upnp = null;
        foreach (var location in (await allSsdp.ConfigureAwait(false)).SelectMany(found => found[address]).Take(3))
        {
            upnp ??= await web.ReadDescriptionAsync(location, address, cancellationToken).ConfigureAwait(false);
        }

        var name = mdns?.FriendlyName ?? mdns?.HostName ?? await netBiosName.ConfigureAwait(false) ?? upnp?.Name;
        cancellationToken.ThrowIfCancellationRequested();

        var model = mdns?.Model ?? upnp?.Model;
        var services = mdns?.Services ?? [];
        return new DeviceDetails
        {
            Name = name,
            Maker = upnp?.Maker,
            Model = model,
            WebTitle = page?.Title,
            WebAddress = page?.Address,
            OpenPorts = ports,
            Services = services,
            Type = DeviceTypes.Guess(
                subnets.Any(subnet => address.Equals(subnet.Gateway)), ports, services,
                model, upnp?.Maker ?? device.Manufacturer, upnp?.DeviceType),
        };
    }
}
