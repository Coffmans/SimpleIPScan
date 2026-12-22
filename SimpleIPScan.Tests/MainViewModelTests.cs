using System.Net;
using System.Net.NetworkInformation;
using SimpleIPScan.Core;
using SimpleIPScan.Core.ViewModels;

namespace SimpleIPScan.Tests;

public class MainViewModelTests
{
    private static readonly PhysicalAddress XeroxMac = PhysicalAddress.Parse("00-00-00-12-34-56");

    private static MainViewModel Create(FakeNetwork network, string start = "10.0.0.1", string end = "10.0.0.20") =>
        new(() => new NetworkScanner(network, network, network), subnet: null) { StartAddress = start, EndAddress = end };

    private static FakeNetwork SmallNetwork() => new()
    {
        Ping = async (address, token) =>
        {
            // Finish in a jumbled order.
            await Task.Delay(Random.Shared.Next(20), token);
            return address == "10.0.0.5" ? TimeSpan.FromMilliseconds(4) : null;
        },
        Mac = address => address == "10.0.0.9" ? XeroxMac : null,
        Name = address => new HostNameResult(address == "10.0.0.12" ? "old-laptop" : null),
    };

    private static string[] Visible(MainViewModel model) =>
        model.Devices.Where(model.IsVisible).Select(device => device.Address).ToArray();

    [Fact]
    public void Starts_with_the_local_network()
    {
        var subnet = new LocalSubnet(IPAddress.Parse("192.168.1.20"), 24, null, IPAddress.Parse("192.168.1.1"));
        var model = new MainViewModel(() => throw new InvalidOperationException(), subnet);
        Assert.Equal(("192.168.1.1", "192.168.1.254"), (model.StartAddress, model.EndAddress));
    }

    [Fact]
    public async Task Lists_devices_in_address_order()
    {
        var model = Create(SmallNetwork());
        await model.ScanAsync();

        Assert.Equal(Enumerable.Range(1, 20).Select(n => $"10.0.0.{n}"), model.Devices.Select(d => d.Address));
        Assert.Equal((2, 20, false), (model.OnlineCount, model.ScannedCount, model.IsScanning));
        Assert.StartsWith("Scanned 20 addresses", model.StatusText);
    }

    [Fact]
    public async Task Filters_unused_addresses_and_search_text()
    {
        var model = Create(SmallNetwork());
        await model.ScanAsync();
        var refreshes = 0;
        model.FilterChanged += (_, _) => refreshes++;

        Assert.Equal(["10.0.0.5", "10.0.0.9", "10.0.0.12"], Visible(model));
        model.SearchText = " xerox ";
        Assert.Equal(["10.0.0.9"], Visible(model));
        model.SearchText = "OLD-lap";
        Assert.Equal(["10.0.0.12"], Visible(model));
        model.SearchText = "";
        model.ShowUnused = true;
        Assert.Equal(20, Visible(model).Length);
        Assert.Equal(4, refreshes);
    }

    [Fact]
    public async Task Scanning_again_replaces_the_old_results()
    {
        var model = Create(SmallNetwork());
        await model.ScanAsync();
        model.SelectedDevice = model.Devices[4];
        model.EndAddress = "10.0.0.5";
        await model.ScanAsync();

        Assert.Equal((5, 1), (model.ScannedCount, model.OnlineCount));
        Assert.Null(model.SelectedDevice);
    }

    [Fact]
    public async Task Bad_input_shows_an_error_and_a_good_scan_clears_it()
    {
        var model = Create(SmallNetwork(), end: "nonsense");
        await model.ScanAsync();
        Assert.Contains("end address is not valid", model.Error);
        Assert.Empty(model.Devices);

        model.EndAddress = "10.0.0.2";
        await model.ScanAsync();
        Assert.Null(model.Error);
    }

    [Fact]
    public async Task Can_be_cancelled_and_used_again()
    {
        var network = new FakeNetwork
        {
            Ping = async (_, token) => { await Task.Delay(Timeout.Infinite, token); return null; },
        };
        var model = Create(network);
        var scan = model.ScanAsync();
        Assert.Equal((true, "Cancel"), (model.IsScanning, model.ScanButtonText));

        model.Cancel();
        await scan;
        Assert.Equal((false, true, "Scan"), (model.IsScanning, model.CanScanOrCancel, model.ScanButtonText));
        Assert.StartsWith("Cancelled after 0 of 20", model.StatusText);
    }

    [Fact]
    public async Task An_unexpected_error_is_shown_and_does_not_leave_it_stuck()
    {
        var model = Create(new FakeNetwork { Mac = _ => throw new InvalidOperationException("boom") });
        await model.ScanAsync();
        Assert.Contains("boom", model.Error);
        Assert.True(model.IsIdle);
    }

    [Fact]
    public void Csv_quotes_values_and_disarms_formulas()
    {
        var result = new ScanResult
        {
            Address = IPAddress.Parse("10.0.0.5"),
            PingTime = TimeSpan.FromMilliseconds(4),
            HostName = "=cmd|\"x\",1",
        };
        var device = new DeviceViewModel(result.Address, result, known: null, DeviceState.Online);
        var writer = new StringWriter();
        CsvExport.Write(writer, [device]);

        Assert.Equal("\"10.0.0.5\",\"Online\",\"'=cmd|\"\"x\"\",1\",\"4 ms\",\"\",\"\",\"\",\"\",\"\",\"\",\"\"", writer.ToString().Split("\r\n")[1]);
    }
}
