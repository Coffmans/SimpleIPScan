using System.Net;

namespace SimpleIPScan.Core.Identification;

public sealed record MdnsInfo(string? HostName, string? FriendlyName, string? Model, IReadOnlyList<string> Services);

/// <summary>
/// Asks all devices on a network what they offer, with mDNS. Apple devices, printers,
/// Chromecasts and many smart home devices answer.
/// </summary>
public static class MdnsProbe
{
    private static readonly IPEndPoint Everyone = new(IPAddress.Parse("224.0.0.251"), 5353);

    private static readonly string[] Questions = new[]
    {
        "_services._dns-sd._udp", "_airplay._tcp", "_raop._tcp", "_companion-link._tcp", "_device-info._tcp",
        "_googlecast._tcp", "_spotify-connect._tcp", "_sonos._tcp", "_ipp._tcp", "_printer._tcp",
        "_pdl-datastream._tcp", "_hap._tcp", "_http._tcp", "_smb._tcp", "_ssh._tcp", "_workstation._tcp",
        "_axis-video._tcp", "_home-assistant._tcp",
    }.Select(name => name + ".local").ToArray();

    public static async Task<IReadOnlyDictionary<IPAddress, MdnsInfo>> FindAsync(
        IPAddress localAddress, CancellationToken cancellationToken, IPEndPoint? destination = null)
    {
        var replies = await UdpQuery.SendAsync(
            localAddress, destination ?? Everyone, DnsMessage.CreatePtrQuestion(Questions),
            TimeSpan.FromSeconds(3), sendCount: 3, maxReplies: 5000, cancellationToken).ConfigureAwait(false);

        return replies
            .GroupBy(reply => reply.Sender)
            .ToDictionary(group => group.Key, group =>
                Interpret(group.Key, group.SelectMany(reply => DnsMessage.ReadRecords(reply.Data)).ToList()));
    }

    internal static MdnsInfo Interpret(IPAddress device, IReadOnlyCollection<DnsRecord> records)
    {
        // Some devices also answer for others, so prefer the name that belongs to this address.
        var targets = records.Where(record => record.Type == DnsType.Srv && record.Target.Length > 0)
            .Select(record => record.Target[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var hostName = records.FirstOrDefault(record => device.Equals(record.Address) && record.Name.Length > 0)?.Name[0]
            ?? (targets.Count == 1 ? targets[0] : null);

        // "_ipp._tcp.local" points to a printer, and the list of services points to "_ipp._tcp.local".
        var services = records.Where(record => record.Type == DnsType.Ptr)
            .SelectMany(record => new[] { record.Name, record.Target })
            .Where(name => name.Length > 0 && name[0].StartsWith('_') && name[0] != "_services")
            .Select(name => DeviceDetails.Clean(name[0][1..].ToLowerInvariant()))
            .OfType<string>().Distinct().Order().Take(20).ToList();

        var texts = records.SelectMany(record => record.Texts).ToList();
        string? Text(string key) => DeviceDetails.Clean(texts
            .Where(text => text.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
            .Select(text => text[(key.Length + 1)..])
            .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text)));

        return new MdnsInfo(
            DeviceDetails.Clean(hostName),
            Text("fn"), // Chromecast
            Text("ty") /* Printers */ ?? Text("md") /* Chromecast, HomeKit */ ?? Text("model") ?? Text("am") /* Apple */,
            services);
    }
}
