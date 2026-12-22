using System.Net.NetworkInformation;
using SimpleIPScan.Core;
using SimpleIPScan.Core.History;
using SimpleIPScan.Core.Identification;
using SimpleIPScan.Core.ViewModels;

namespace SimpleIPScan.Tests;

public sealed class MainViewModelDetailsTests : IDisposable
{
    private static readonly DeviceDetails Printer = new()
    {
        Name = "Office printer", Type = "Printer", Maker = "Acme", Model = "P-100",
        WebTitle = "P-100 status", WebAddress = "https://10.0.0.2/", OpenPorts = [443, 9100],
    };

    private readonly TemporaryHistory _file = new();

    public void Dispose() => _file.Dispose();

    private MainViewModel Create(
        Func<string, CancellationToken, Task<DeviceDetails>> identify, DeviceHistory? history = null)
    {
        var network = new FakeNetwork
        {
            Mac = address => address is "10.0.0.2" or "10.0.0.4" ? PhysicalAddress.Parse("DA-A1-19-00-00-0" + address[^1]) : null,
        };
        return new MainViewModel(
            () => new NetworkScanner(network, network, network), null, history, () => new FakeIdentifier(identify))
        {
            StartAddress = "10.0.0.1",
            EndAddress = "10.0.0.9",
        };
    }

    [Fact]
    public async Task Shows_details_and_finds_them_when_searching()
    {
        var model = Create((address, _) => Task.FromResult(address == "10.0.0.2" ? Printer : new DeviceDetails()));
        await model.ScanAsync();

        var device = model.Devices[1];
        Assert.Equal(("Office printer", "Printer", "Acme", "https://10.0.0.2/"),
            (device.Name, device.Type, device.Manufacturer, device.WebAddress));
        Assert.Contains(new DetailField("Open ports", "443 (Secure web)\n9100 (Printing)"), device.Fields);
        Assert.DoesNotContain(model.Devices[3].Fields, item => item.Label == "Open ports");
        Assert.Equal((2, 2), (model.Progress, model.ProgressMaximum));

        model.SearchText = "p-100";
        Assert.Same(device, Assert.Single(model.Devices, model.IsVisible));
    }

    [Fact]
    public async Task Remembers_details_for_the_next_start()
    {
        await Create((_, _) => Task.FromResult(Printer), _file.History).ScanAsync();
        var model = Create((_, _) => throw new InvalidOperationException(), _file.History);
        Assert.Equal("Printer", model.Devices[0].Type);

        model.IdentifyDevices = false;
        await model.ScanAsync();
        Assert.Null(model.Error);
        Assert.Equal("Printer", model.Devices[1].Type);
    }

    [Fact]
    public async Task Cancelling_the_closer_look_keeps_the_scan()
    {
        var reached = new TaskCompletionSource();
        var model = Create(async (address, token) =>
        {
            if (address == "10.0.0.4")
            {
                reached.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            }

            return Printer;
        }, _file.History);

        var scan = model.ScanAsync();
        await reached.Task;
        model.Cancel();
        await scan;

        Assert.StartsWith("Scanned 9 addresses", model.StatusText);
        Assert.Contains("not finished", model.StatusText);
        Assert.Equal(("Printer", ""), (model.Devices[1].Type, model.Devices[3].Type));
        Assert.Equal(2, _file.History.GetDevices().Count);
    }

    [Fact]
    public async Task A_failing_closer_look_keeps_the_scan()
    {
        var model = Create((_, _) => throw new InvalidOperationException("boom"), _file.History);
        await model.ScanAsync();
        Assert.Contains("boom", model.Error);
        Assert.Equal(2, _file.History.GetDevices().Count);
    }

    [Fact]
    public async Task New_details_do_not_disturb_a_name_being_typed()
    {
        var model = Create((_, _) => Task.FromResult(Printer), _file.History);
        await model.ScanAsync();
        var changed = new List<string?>();
        model.Devices[1].PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        model.Devices[1].AddDetails(Printer);
        Assert.Contains(nameof(DeviceViewModel.Fields), changed);
        Assert.DoesNotContain(nameof(DeviceViewModel.CustomName), changed);

        model.Devices[1].CustomName = "Mine";
        Assert.Contains(nameof(DeviceViewModel.CustomName), changed);
    }
}
