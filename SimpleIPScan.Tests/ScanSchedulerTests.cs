using System.Net;
using System.Net.NetworkInformation;
using SimpleIPScan.Core;
using SimpleIPScan.Core.History;
using SimpleIPScan.Core.Identification;
using SimpleIPScan.Core.Scheduling;
using SimpleIPScan.Core.ViewModels;

namespace SimpleIPScan.Tests;

public sealed class ScanSchedulerTests : IDisposable
{
    private static readonly NetworkIdentity Home = new("10.0.0.1", "AA");
    private static readonly NetworkIdentity Cafe = new("10.0.0.1", "BB");

    private readonly TemporaryHistory _file = new();
    private readonly Dictionary<string, string> _devices = new() { ["10.0.0.1"] = "00-00-00-00-00-01" };
    private readonly List<string> _identified = [];
    private readonly List<KnownDevice> _alerts = [];
    private readonly MainViewModel _model;
    private readonly ScanScheduler _scheduler;
    private NetworkIdentity? _network = Home;

    public ScanSchedulerTests()
    {
        var network = new FakeNetwork
        {
            Mac = address => _devices.TryGetValue(address, out var mac) ? PhysicalAddress.Parse(mac) : null,
        };
        _model = new MainViewModel(
            () => new NetworkScanner(network, network, network), null, _file.History,
            () => new FakeIdentifier((address, _) =>
            {
                _identified.Add(address);
                return Task.FromResult(new DeviceDetails { Type = "Printer" });
            }))
        {
            StartAddress = "10.0.0.1",
            EndAddress = "10.0.0.9",
        };
        _scheduler = CreateScheduler();
        _scheduler.NewDevicesFound += (_, devices) => _alerts.AddRange(devices);
    }

    private SettingsFile Settings => new(_file.FilePath + ".json");

    private ScanScheduler CreateScheduler() => new(_model, Settings, () => Task.FromResult(_network), _file);

    public void Dispose() => _file.Dispose();

    /// <summary>Lets time pass, and returns whether a scan ran.</summary>
    private async Task<bool> After(int minutes)
    {
        _file.Now += TimeSpan.FromMinutes(minutes);
        var scanned = false;
        void Watch(object? sender, System.ComponentModel.PropertyChangedEventArgs e) =>
            scanned |= e.PropertyName == nameof(MainViewModel.IsScanning);
        _model.PropertyChanged += Watch;
        await _scheduler.CheckAsync();
        _model.PropertyChanged -= Watch;
        return scanned;
    }

    [Fact]
    public async Task Scans_at_the_chosen_interval()
    {
        Assert.False(await After(100));
        Assert.Null(await _scheduler.EnableAsync(30));
        Assert.True(await After(0));
        Assert.False(await After(29));
        Assert.True(await After(1));
        Assert.StartsWith("Scheduled scan at", _model.StatusText);

        _scheduler.Disable();
        Assert.False(await After(100));
    }

    [Fact]
    public async Task Only_scans_the_network_it_was_set_up_for()
    {
        await _scheduler.EnableAsync(30);
        await After(0);
        _network = Cafe;
        Assert.False(await After(60));
        _network = null;
        Assert.False(await After(1));
        _network = Home;
        Assert.True(await After(1));
    }

    [Fact]
    public async Task Alerts_about_new_devices_once()
    {
        await _scheduler.EnableAsync(30);
        await After(0);
        Assert.Empty(_alerts); // The first scan is the starting point.

        _devices["10.0.0.5"] = "00-00-00-00-00-05";
        await After(30);
        Assert.Equal("10.0.0.5", Assert.Single(_alerts).Address.ToString());
        await After(30);
        Assert.Single(_alerts);
        Assert.Equal(["10.0.0.1", "10.0.0.5"], _identified); // Each device only once.
    }

    [Fact]
    public async Task Background_scans_do_not_disturb_the_list()
    {
        _devices["10.0.0.5"] = "00-00-00-00-00-05";
        await _model.ScanAsync();
        var row = _model.Devices.Single(device => device.Address == "10.0.0.5");
        _model.SelectedDevice = row;
        row.CustomName = "Mine";
        await _scheduler.EnableAsync(30);

        // The window shows other addresses than the ones scheduled.
        _model.StartAddress = "10.0.0.200";
        _devices["10.0.0.3"] = "00-00-00-00-00-03";
        await After(0);

        Assert.Same(row, _model.SelectedDevice);
        Assert.Contains(row, _model.Devices);
        Assert.Equal(Enumerable.Range(1, 9).Select(n => $"10.0.0.{n}"), _model.Devices.Select(d => d.Address));
        Assert.Equal(DeviceState.New, _model.Devices[2].State);
        Assert.Equal((3, "10.0.0.200"), (_model.OnlineCount, _model.StartAddress));

        _devices.Remove("10.0.0.5");
        await After(30);
        Assert.Equal((DeviceState.Offline, "Mine"), (row.State, row.Name));

        _devices.Clear(); // Connection lost
        await After(30);
        Assert.Equal(DeviceState.Online, _model.Devices[0].State);
    }

    [Fact]
    public async Task Remembers_the_schedule()
    {
        await _scheduler.EnableAsync(60);
        Assert.True(_scheduler.ShouldExplainTray());
        Assert.False(_scheduler.ShouldExplainTray());

        var restarted = CreateScheduler();
        Assert.Equal(new Schedule(60, "10.0.0.1", "10.0.0.9", Home), restarted.Schedule);
        Assert.Equal("Scans every hour", restarted.ButtonText);
        Assert.False(restarted.ShouldExplainTray());
    }

    [Fact]
    public async Task Explains_why_it_cannot_be_enabled()
    {
        _network = null;
        Assert.Contains("not connected", await _scheduler.EnableAsync(60));
        _model.EndAddress = "nonsense";
        Assert.Contains("end address", await _scheduler.EnableAsync(60));
        Assert.False(_scheduler.IsEnabled);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("null")]
    [InlineData("""{ "Schedule": { "IntervalMinutes": 0, "StartAddress": "10.0.0.1", "EndAddress": "10.0.0.9", "Network": { "Gateway": "x" } } }""")]
    [InlineData("""{ "Schedule": { "IntervalMinutes": 60, "StartAddress": "10.0.0.1", "EndAddress": "10.0.0.9" } }""")]
    [InlineData("""{ "Schedule": { "IntervalMinutes": 60, "Network": { "Gateway": "x" } } }""")]
    public void Ignores_damaged_settings(string content)
    {
        File.WriteAllText(_file.FilePath + ".json", content);
        Assert.Equal(new AppSettings(), Settings.Load());
    }

    [Fact]
    public void Recognizes_networks()
    {
        Assert.True(Home.Matches(Home));
        Assert.False(Home.Matches(Cafe));
        Assert.False(Home.Matches(new NetworkIdentity("10.0.0.1", null)));
        Assert.True(new NetworkIdentity("10.0.0.1", null).Matches(Home));
        Assert.False(new NetworkIdentity("10.0.0.2", null).Matches(Home));
    }

    [Fact]
    public async Task Finds_the_network_by_its_router()
    {
        var probe = new FakeNetwork { Mac = address => address == "10.0.0.1" ? PhysicalAddress.Parse("00-00-00-00-00-01") : null };
        var subnet = new LocalSubnet(IPAddress.Parse("10.0.0.7"), 24, null, IPAddress.Parse("10.0.0.1"));
        Assert.Equal(new NetworkIdentity("10.0.0.1", "00:00:00:00:00:01"), await NetworkIdentity.FindAsync([subnet], probe, default));
        Assert.Null(await NetworkIdentity.FindAsync([], probe, default));
    }

    [Fact]
    public void Describes_new_devices()
    {
        KnownDevice Device(int last, string? host, string? maker, string? type) => new()
        {
            Id = last, Address = IPAddress.Parse($"10.0.0.{last}"), HostName = host, Manufacturer = maker,
            Details = new DeviceDetails { Type = type }, FirstSeen = default, LastSeen = default, IsOnline = true,
        };

        Assert.Equal(("New device on your network", "tv (10.0.0.5, TV or speaker)"),
            ScanScheduler.DescribeNewDevices([Device(5, "tv", "Acme", "TV or speaker")]));
        Assert.Equal(("New device on your network", "10.0.0.6"),
            ScanScheduler.DescribeNewDevices([Device(6, null, MacVendors.PrivateAddress, null)]));
        var (title, text) = ScanScheduler.DescribeNewDevices(
            Enumerable.Range(1, 5).Select(n => Device(n, null, "Acme", null)).ToList());
        Assert.Equal("5 new devices on your network", title);
        Assert.Equal("10.0.0.1 (Acme)\n10.0.0.2 (Acme)\n10.0.0.3 (Acme)\nand 2 more", text);
    }
}
