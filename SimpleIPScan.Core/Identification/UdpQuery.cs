using System.Net;
using System.Net.Sockets;

namespace SimpleIPScan.Core.Identification;

public readonly record struct UdpReply(IPAddress Sender, byte[] Data);

/// <summary>Sends a question over UDP and collects the answers.</summary>
internal static class UdpQuery
{
    /// <param name="localAddress">The address of the network adapter to use.</param>
    /// <param name="sendCount">How often to ask, as UDP messages can get lost.</param>
    /// <param name="maxReplies">Stops early after this many replies.</param>
    /// <returns>The replies so far, also after being cancelled.</returns>
    public static async Task<List<UdpReply>> SendAsync(
        IPAddress localAddress, IPEndPoint destination, byte[] question, TimeSpan duration,
        int sendCount, int maxReplies, CancellationToken cancellationToken)
    {
        var replies = new List<UdpReply>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(duration);

        try
        {
            using var client = new UdpClient(new IPEndPoint(localAddress, 0));
            if (destination.Address.GetAddressBytes()[0] is >= 224 and < 240)
            {
                client.Client.SetSocketOption(
                    SocketOptionLevel.IP, SocketOptionName.MulticastInterface, localAddress.GetAddressBytes());
            }

            var sending = SendRepeatedlyAsync(client, destination, question, sendCount, timeout.Token);
            while (replies.Count < maxReplies)
            {
                try
                {
                    var reply = await client.ReceiveAsync(timeout.Token).ConfigureAwait(false);
                    replies.Add(new UdpReply(reply.RemoteEndPoint.Address, reply.Buffer));
                }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionReset)
                {
                    // Windows reports "port closed" this way. Nothing more will come from a single device.
                    if (maxReplies == 1)
                    {
                        break;
                    }
                }
            }

            await timeout.CancelAsync().ConfigureAwait(false);
            await sending.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Time is up, which is the normal way for this to end.
        }
        catch (SocketException)
        {
            // This adapter cannot be used, for example because it was just disconnected.
        }

        return replies;
    }

    private static async Task SendRepeatedlyAsync(
        UdpClient client, IPEndPoint destination, byte[] question, int count, CancellationToken cancellationToken)
    {
        try
        {
            for (var sent = 0; sent < count; sent++)
            {
                if (sent > 0)
                {
                    await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                }

                await client.SendAsync(question, destination, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // The receiving side notices the same problem or has finished.
        }
    }
}
