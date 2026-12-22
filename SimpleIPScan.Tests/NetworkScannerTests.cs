using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using SimpleIPScan.Core;

namespace SimpleIPScan.Tests;

public class NetworkScannerTests
{
    private static readonly PhysicalAddress XeroxMac = PhysicalAddress.Parse("00-00-00-12-34-56");

    private sealed class FakeNetwork : IPingProbe, IMacAddressProbe, IHostNameProbe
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

    private static async Task<(ScanSummary Summary, List<ScanResult> Results)> Scan(
        FakeNetwork network, string start, string end, int maxParallel = 8, CancellationToken token = default)
    {
        Assert.True(IpRange.TryCreate(start, end, out var range, out _));
        var results = new ConcurrentBag<ScanResult>();
        var summary = await new NetworkScanner(network, network, network, maxParallel)
            .ScanAsync(range, results.Add, token);
        return (summary, results.ToList());
    }

    [Fact]
    public async Task A_dns_name_alone_does_not_make_a_device_online()
    {
        var network = new FakeNetwork { Name = _ => new HostNameResult("old-laptop") };
        var (summary, results) = await Scan(network, "10.0.0.1", "10.0.0.1");

        Assert.Equal(HostStatus.NameOnly, Assert.Single(results).Status);
        Assert.Equal(0, summary.Online);
    }

    [Fact]
    public async Task A_failed_dns_lookup_does_not_hide_a_live_device()
    {
        var network = new FakeNetwork
        {
            Ping = (_, _) => Task.FromResult<TimeSpan?>(TimeSpan.FromMilliseconds(3)),
            Name = _ => new HostNameResult(null, Failed: true),
        };
        var (summary, results) = await Scan(network, "10.0.0.1", "10.0.0.1");

        var result = Assert.Single(results);
        Assert.Equal(HostStatus.Online, result.Status);
        Assert.Equal(3, result.PingTime!.Value.TotalMilliseconds);
        Assert.Equal(1, summary.NameLookupFailures);
    }

    [Fact]
    public async Task A_device_that_ignores_pings_is_found_by_arp()
    {
        var (_, results) = await Scan(new FakeNetwork { Mac = _ => XeroxMac }, "10.0.0.1", "10.0.0.1");

        var result = Assert.Single(results);
        Assert.Equal(HostStatus.Online, result.Status);
        Assert.Null(result.PingTime);
        Assert.Equal("XEROX CORPORATION", result.Manufacturer);
    }

    [Fact]
    public async Task Reports_every_address_once_and_scans_in_parallel_up_to_the_limit()
    {
        var running = 0;
        var peak = 0;
        var gate = new Lock();
        var network = new FakeNetwork
        {
            Ping = async (address, token) =>
            {
                lock (gate) peak = Math.Max(peak, ++running);
                await Task.Delay(5, token);
                lock (gate) running--;
                return address.EndsWith(".7") ? TimeSpan.Zero : null;
            },
        };
        var (summary, results) = await Scan(network, "10.0.0.0", "10.0.0.255", maxParallel: 16);

        Assert.Equal(256, results.Select(result => result.Address).Distinct().Count());
        Assert.Equal(256, results.Count);
        Assert.Equal((256, 1, false), (summary.Scanned, summary.Online, summary.Cancelled));
        Assert.InRange(peak, 2, 16);
    }

    [Fact]
    public async Task Cancelling_stops_early_and_keeps_finished_results()
    {
        using var source = new CancellationTokenSource();
        var network = new FakeNetwork
        {
            Ping = async (address, token) =>
            {
                if (address == "10.0.0.5")
                {
                    source.Cancel();
                    await Task.Delay(Timeout.Infinite, token);
                }

                return TimeSpan.Zero;
            },
        };
        var (summary, results) = await Scan(network, "10.0.0.1", "10.0.0.200", maxParallel: 1, source.Token);

        Assert.True(summary.Cancelled);
        Assert.Equal(4, summary.Scanned);
        Assert.Equal(4, results.Count);
    }

    [Fact]
    public async Task Unexpected_errors_are_not_swallowed()
    {
        var network = new FakeNetwork { Mac = _ => throw new InvalidOperationException("boom") };
        await Assert.ThrowsAsync<InvalidOperationException>(() => Scan(network, "10.0.0.1", "10.0.0.9"));
    }
}
