using System.Net;
using System.Text;

namespace SimpleIPScan.Core.Identification;

/// <summary>Asks Windows computers, and others that share files the same way, for their name.</summary>
public sealed class NetBiosProbe(int port = 137)
{
    // A "node status" request for the name "*", in the protocol's own encoding.
    private static readonly byte[] Question =
    [
        0x53, 0x49, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0,
        32, .. Encoding.ASCII.GetBytes("CK" + new string('A', 30)), 0,
        0, 0x21, 0, 1,
    ];

    public async Task<string?> FindNameAsync(IPAddress address, CancellationToken cancellationToken)
    {
        var replies = await UdpQuery.SendAsync(
            IPAddress.Any, new IPEndPoint(address, port), Question,
            TimeSpan.FromSeconds(1.5), sendCount: 2, maxReplies: 1, cancellationToken).ConfigureAwait(false);
        return replies.Count > 0 && replies[0].Sender.Equals(address) ? ParseName(replies[0].Data) : null;
    }

    internal static string? ParseName(ReadOnlySpan<byte> reply)
    {
        const int countOffset = 56;
        const int entryLength = 18;
        if (reply.Length <= countOffset)
        {
            return null;
        }

        for (var index = 0; index < reply[countOffset]; index++)
        {
            var start = countOffset + 1 + index * entryLength;
            if (reply.Length < start + entryLength)
            {
                break;
            }

            // Type 0 is the computer's name, unless it is marked as the name of a group.
            var entry = reply.Slice(start, entryLength);
            if (entry[15] == 0 && (entry[16] & 0x80) == 0)
            {
                return DeviceDetails.Clean(Encoding.Latin1.GetString(entry[..15]));
            }
        }

        return null;
    }
}
