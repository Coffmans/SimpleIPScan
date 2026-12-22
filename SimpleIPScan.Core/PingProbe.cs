using System.Net;
using System.Net.NetworkInformation;

namespace SimpleIPScan.Core;

public sealed class PingProbe : IPingProbe
{
    // Phones and other sleeping Wi-Fi devices often miss the first ping.
    private const int Attempts = 2;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    public async Task<TimeSpan?> PingAsync(IPAddress address, CancellationToken cancellationToken)
    {
        using var ping = new Ping();

        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            try
            {
                var reply = await ping.SendPingAsync(address, Timeout, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                // A ping to a broadcast address is answered by some other device.
                if (reply.Status == IPStatus.Success && address.Equals(reply.Address))
                {
                    return TimeSpan.FromMilliseconds(reply.RoundtripTime);
                }
            }
            catch (PingException)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        return null;
    }
}
