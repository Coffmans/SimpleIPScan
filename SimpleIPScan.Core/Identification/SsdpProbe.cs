using System.Net;
using System.Text;

namespace SimpleIPScan.Core.Identification;

/// <summary>Finds devices with UPnP, such as routers, TVs, speakers and media servers.</summary>
public static class SsdpProbe
{
    private static readonly IPEndPoint Everyone = new(IPAddress.Parse("239.255.255.250"), 1900);

    private static readonly byte[] Question = Encoding.ASCII.GetBytes(
        "M-SEARCH * HTTP/1.1\r\n" +
        "HOST: 239.255.255.250:1900\r\n" +
        "MAN: \"ssdp:discover\"\r\n" +
        "MX: 2\r\n" +
        "ST: upnp:rootdevice\r\n\r\n");

    /// <returns>For each device, where it says its descriptions are.</returns>
    public static async Task<ILookup<IPAddress, string>> FindAsync(
        IPAddress localAddress, CancellationToken cancellationToken, IPEndPoint? destination = null)
    {
        var replies = await UdpQuery.SendAsync(
            localAddress, destination ?? Everyone, Question,
            TimeSpan.FromSeconds(3.5), sendCount: 2, maxReplies: 5000, cancellationToken).ConfigureAwait(false);

        return replies
            .Select(reply => (reply.Sender, Location: ParseLocation(reply.Data)))
            .Where(reply => reply.Location is not null)
            .Distinct()
            .ToLookup(reply => reply.Sender, reply => reply.Location!);
    }

    internal static string? ParseLocation(byte[] reply)
    {
        var lines = Encoding.ASCII.GetString(reply).Split('\n', StringSplitOptions.TrimEntries);
        return lines[0].StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase)
            ? lines.FirstOrDefault(line => line.StartsWith("LOCATION:", StringComparison.OrdinalIgnoreCase))?["LOCATION:".Length..].Trim()
            : null;
    }
}
