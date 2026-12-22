using System.Diagnostics;
using System.Net;

namespace SimpleIPScan.Core;

/// <summary>Scans a range of addresses, checking many at the same time.</summary>
public sealed class NetworkScanner(
    IPingProbe pingProbe,
    IMacAddressProbe macAddressProbe,
    IHostNameProbe hostNameProbe,
    int maxParallel = 64)
{
    /// <summary>Creates a scanner for the networks this computer is connected to right now.</summary>
    public static NetworkScanner CreateDefault() =>
        new(new PingProbe(), new ArpProbe(LocalNetwork.GetSubnets()), new DnsHostNameProbe());

    /// <param name="onResult">
    /// Called once per address, in no particular order and from several threads at once.
    /// </param>
    /// <remarks>Cancelling is not an error: the summary covers the addresses finished by then.</remarks>
    public async Task<ScanSummary> ScanAsync(
        IpRange range,
        Action<ScanResult> onResult,
        CancellationToken cancellationToken = default)
    {
        var watch = Stopwatch.StartNew();
        var scanned = 0;
        var online = 0;
        var lookupFailures = 0;
        var cancelled = false;

        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = maxParallel,
            CancellationToken = cancellationToken,
        };

        try
        {
            await Parallel.ForEachAsync(range.Addresses(), options, async (address, token) =>
            {
                ScanResult result;
                try
                {
                    result = await ScanAddressAsync(address, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    // Caught here, not only below, because Visual Studio stops on
                    // exceptions that pass from this code into the framework.
                    return;
                }

                Interlocked.Increment(ref scanned);
                if (result.Status == HostStatus.Online)
                {
                    Interlocked.Increment(ref online);
                }

                if (result.NameLookupFailed)
                {
                    Interlocked.Increment(ref lookupFailures);
                }

                onResult(result);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            cancelled = true;
        }

        return new ScanSummary(scanned, online, lookupFailures, watch.Elapsed, cancelled);
    }

    private async Task<ScanResult> ScanAddressAsync(IPAddress address, CancellationToken cancellationToken)
    {
        var ping = pingProbe.PingAsync(address, cancellationToken);
        var mac = macAddressProbe.FindAsync(address, cancellationToken);
        var name = hostNameProbe.FindAsync(address, cancellationToken);
        await Task.WhenAll(ping, mac, name).ConfigureAwait(false);

        return new ScanResult
        {
            Address = address,
            PingTime = ping.Result,
            MacAddress = mac.Result,
            Manufacturer = mac.Result is { } found ? MacVendors.Find(found) : null,
            HostName = name.Result.Name,
            NameLookupFailed = name.Result.Failed,
        };
    }
}
