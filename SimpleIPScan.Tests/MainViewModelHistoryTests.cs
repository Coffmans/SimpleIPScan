using System.Net.NetworkInformation;
using SimpleIPScan.Core;
using SimpleIPScan.Core.ViewModels;

namespace SimpleIPScan.Tests;

public sealed class MainViewModelHistoryTests : IDisposable
{
    private readonly TemporaryHistory _file = new();
    private readonly Dictionary<string, string> _devices = new()
    {
        ["10.0.0.1"] = "00-00-00-00-00-01",
        ["10.0.0.5"] = "00-00-00-00-00-05",
    };

    public void Dispose() => _file.Dispose();

    private MainViewModel Create()
    {
        var network = new FakeNetwork
        {
            Mac = address => _devices.TryGetValue(address, out var mac) ? PhysicalAddress.Parse(mac) : null,
        };
        return new MainViewModel(() => new NetworkScanner(network, network, network), null, _file.History)
        {
            StartAddress = "10.0.0.1",
            EndAddress = "10.0.0.9",
        };
    }

    private static (string, DeviceState)[] Visible(MainViewModel model) =>
        model.Devices.Where(model.IsVisible).Select(device => (device.Address, device.State)).ToArray();

    [Fact]
    public async Task Remembers_devices_and_names_after_a_restart()
    {
        var model = Create();
        await model.ScanAsync();
        Assert.Contains("Later scans will show what changed", model.StatusText);
        model.Devices[0].CustomName = " Router ";
        Assert.Equal("Router", model.Devices[0].Title);

        model = Create();
        Assert.Equal([("10.0.0.1", DeviceState.NotChecked), ("10.0.0.5", DeviceState.NotChecked)], Visible(model));
        Assert.Equal((0, "Router"), (model.ScannedCount, model.Devices[0].Name));

        await model.ScanAsync();
        Assert.Equal("Router", model.Devices[0].Name);
        Assert.EndsWith("Nothing changed", model.StatusText);

        model.Devices[0].CustomName = "";
        Assert.Equal("", model.Devices[0].Name);
    }

    [Fact]
    public async Task Shows_new_moved_and_offline_devices()
    {
        var model = Create();
        await model.ScanAsync();

        // 5 goes offline and a new device takes its address; another new device appears.
        _devices["10.0.0.5"] = "00-00-00-00-00-66";
        _devices["10.0.0.7"] = "00-00-00-00-00-07";
        await model.ScanAsync();

        Assert.Equal(
            [
                ("10.0.0.1", DeviceState.Online), ("10.0.0.5", DeviceState.New),
                ("10.0.0.5", DeviceState.Offline), ("10.0.0.7", DeviceState.New),
            ],
            Visible(model));
        Assert.EndsWith("2 new, 1 went offline", model.StatusText);
        Assert.Equal((3, 9), (model.OnlineCount, model.ScannedCount));
        Assert.Equal("Changes (3)", model.ChangesTitle);

        await model.ScanAsync();
        Assert.DoesNotContain(model.Devices, device => device.State == DeviceState.New);
        Assert.EndsWith("Nothing changed", model.StatusText);
    }

    [Fact]
    public async Task Forgetting_removes_offline_rows_but_keeps_online_ones()
    {
        var model = Create();
        await model.ScanAsync();
        _devices.Remove("10.0.0.5");
        await model.ScanAsync();

        model.Forget(model.Devices.Single(device => device.State == DeviceState.Offline));
        model.Forget(model.Devices[0]);

        Assert.Equal([("10.0.0.1", DeviceState.Online)], Visible(model));
        Assert.False(model.Devices[0].IsKnown);
        Assert.Empty(model.Changes);
        Assert.Empty(_file.History.GetDevices());
    }

    [Fact]
    public async Task A_broken_history_file_does_not_stop_scans()
    {
        var model = Create();
        File.WriteAllText(_file.FilePath, new string('x', 5000));
        await model.ScanAsync();

        Assert.Equal(2, model.OnlineCount);
        Assert.Contains("history could not be used", model.Error);
        Assert.True(model.IsIdle);
    }
}
