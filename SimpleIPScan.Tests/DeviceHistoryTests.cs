using System.Net;
using System.Net.NetworkInformation;
using Microsoft.Data.Sqlite;
using SimpleIPScan.Core;
using SimpleIPScan.Core.History;
using SimpleIPScan.Core.Identification;

namespace SimpleIPScan.Tests;

public sealed class DeviceHistoryTests : IDisposable
{
    private const string MacA = "00-00-00-00-00-0A";
    private const string MacB = "00-00-00-00-00-0B";

    private readonly TemporaryHistory _file = new();
    private DeviceHistory History => _file.History;

    public void Dispose() => _file.Dispose();

    private static ScanResult Online(int last, string? mac, string? host = null) => new()
    {
        Address = IPAddress.Parse($"10.0.0.{last}"),
        PingTime = TimeSpan.Zero,
        MacAddress = mac is null ? null : PhysicalAddress.Parse(mac),
        HostName = host,
    };

    /// <summary>Records a scan of 10.0.0.1 to 10.0.0.100, one hour after the previous one.</summary>
    private RecordedScan? Scan(params ScanResult[] results) => Scan(cancelled: false, results);

    private RecordedScan? Scan(bool cancelled, params ScanResult[] results)
    {
        _file.Now += TimeSpan.FromHours(1);
        Assert.True(IpRange.TryCreate("10.0.0.1", "10.0.0.100", out var range, out _));
        return History.RecordScan(range, results, cancelled);
    }

    private ChangeKind[] Kinds() => History.GetChanges(100).Select(change => change.Kind).Order().ToArray();

    [Fact]
    public void The_first_scan_reports_no_changes()
    {
        var scan = Scan(Online(1, MacA), Online(2, null))!;
        Assert.True(scan.IsFirstScan);
        Assert.Empty(scan.NewDeviceIds);
        Assert.Empty(Kinds());
        Assert.Equal(2, History.GetDevices().Count);
    }

    [Fact]
    public void Reports_new_devices()
    {
        Scan(Online(1, MacA));
        var scan = Scan(Online(1, MacA), Online(2, MacB))!;

        Assert.Equal([ChangeKind.NewDevice], Kinds());
        Assert.Equal(scan.Online[IPAddress.Parse("10.0.0.2")].Id, Assert.Single(scan.NewDeviceIds));
    }

    [Fact]
    public void Reports_going_offline_once_and_coming_back()
    {
        Scan(Online(1, MacA), Online(2, MacB));
        var seen = _file.Now;
        Assert.Equal("10.0.0.2", Assert.Single(Scan(Online(1, MacA))!.Offline).Address.ToString());
        Assert.Single(Scan(Online(1, MacA))!.Offline);
        Assert.Equal([ChangeKind.WentOffline], Kinds());
        Assert.Equal(seen, History.GetDevices().Single(device => !device.IsOnline).LastSeen);

        Scan(Online(1, MacA), Online(2, MacB));
        Assert.Equal([ChangeKind.CameOnline, ChangeKind.WentOffline], Kinds());
    }

    [Fact]
    public void Follows_a_device_to_a_new_address_and_keeps_its_name()
    {
        var id = Scan(Online(1, MacA))!.Online.Values.Single().Id;
        History.SetCustomName(id, "Tablet");
        Scan(Online(50, MacA));

        var device = Assert.Single(History.GetDevices());
        Assert.Equal((id, "Tablet", "10.0.0.50"), (device.Id, device.CustomName, device.Address.ToString()));
        var change = Assert.Single(History.GetChanges(10));
        Assert.Equal((ChangeKind.AddressChanged, "Tablet", "Was 10.0.0.1"), (change.Kind, change.DeviceName, change.Details));
    }

    [Fact]
    public void Tells_devices_apart_when_they_swap_addresses()
    {
        Scan(Online(1, MacA), Online(2, MacB));
        Scan(Online(1, MacB), Online(2, MacA));
        Assert.Equal([ChangeKind.AddressChanged, ChangeKind.AddressChanged], Kinds());
        Assert.Equal(2, History.GetDevices().Count);
    }

    [Fact]
    public void A_different_device_at_an_old_address_is_new()
    {
        Scan(Online(1, MacA));
        Scan(Online(1, MacB));
        Assert.Equal([ChangeKind.NewDevice, ChangeKind.WentOffline], Kinds());
    }

    [Fact]
    public void A_mac_address_missing_from_one_scan_changes_nothing()
    {
        Scan(Online(1, MacA));
        Scan(Online(1, null));
        Scan(Online(1, MacA));
        Assert.Empty(Kinds());
        Assert.Equal("00:00:00:00:00:0A", Assert.Single(History.GetDevices()).MacAddress);
    }

    [Fact]
    public void Learns_a_mac_address_even_if_it_is_found_twice()
    {
        Scan(Online(1, null));
        var scan = Scan(Online(1, MacA), Online(2, MacA))!;
        Assert.Empty(Kinds());
        Assert.Equal("00:00:00:00:00:0A", Assert.Single(History.GetDevices()).MacAddress);
        Assert.Equal(2, scan.Online.Count);
    }

    [Fact]
    public void A_device_with_several_addresses_does_not_seem_to_move()
    {
        Scan(Online(1, MacA), Online(2, MacA));
        Scan(Online(1, MacA), Online(2, MacA));
        Scan(Online(1, MacA), Online(2, MacA));
        Assert.Empty(Kinds());
        Assert.Single(History.GetDevices());
    }

    [Fact]
    public void Reports_a_new_host_name_but_not_a_missing_one()
    {
        Scan(Online(1, MacA, "old"));
        Scan(Online(1, MacA));
        Assert.Empty(Kinds());
        Scan(Online(1, MacA, "new"));
        Assert.Equal("Was old, now new", Assert.Single(History.GetChanges(10)).Details);
    }

    [Fact]
    public void Devices_outside_the_range_are_left_alone()
    {
        Scan(Online(1, MacA), Online(200, MacB));
        Assert.Empty(Scan(Online(1, MacA))!.Offline);
        Assert.Empty(Kinds());
    }

    [Fact]
    public void A_cancelled_scan_does_not_mark_devices_offline()
    {
        Scan(Online(1, MacA), Online(2, MacB));
        Assert.Empty(Scan(cancelled: true, Online(1, MacA))!.Offline);
        Assert.Empty(Kinds());
    }

    [Fact]
    public void A_lost_connection_does_not_mark_devices_offline()
    {
        Scan(Online(1, MacA));
        Assert.Null(Scan());
        Assert.True(Assert.Single(History.GetDevices()).IsOnline);
    }

    [Fact]
    public void Forgetting_a_device_deletes_its_changes_and_makes_it_new_again()
    {
        Scan(Online(1, MacA));
        var id = Assert.Single(Scan(Online(1, MacA), Online(2, MacB))!.NewDeviceIds);
        History.Forget(id);
        Assert.Empty(Kinds());
        Assert.Single(History.GetDevices());
        Scan(Online(1, MacA), Online(2, MacB));
        Assert.Equal([ChangeKind.NewDevice], Kinds());
    }

    [Fact]
    public void Survives_reopening()
    {
        Scan(Online(1, MacA));
        var reopened = Assert.Single(new DeviceHistory(_file.FilePath).GetDevices());
        Assert.Equal(_file.Now, reopened.FirstSeen);
    }

    [Fact]
    public void Remembers_details_and_fills_gaps_from_earlier_scans()
    {
        var printer = Online(1, MacA) with
        {
            Details = new DeviceDetails { Name = "Printer", Model = "LaserJet", OpenPorts = [80, 9100], Services = ["ipp"] },
        };
        Scan(printer);
        Scan(Online(1, MacA));
        Assert.Equal([80, 9100], History.GetDevices()[0].Details!.OpenPorts);

        Scan(printer with { Details = new DeviceDetails { OpenPorts = [80], Type = "Printer" } });
        var details = History.GetDevices()[0].Details!;
        Assert.Equal(("Printer", "LaserJet", "Printer"), (details.Name, details.Model, details.Type));
        Assert.Equal([80], details.OpenPorts);
        Assert.Equal(["ipp"], details.Services);
        Assert.Empty(Kinds());

        Scan();
        Scan(Online(2, MacB));
        Assert.Contains(History.GetChanges(10), change => change.DeviceName == "Printer");
    }

    [Fact]
    public void Upgrades_a_history_from_the_previous_version()
    {
        var path = _file.FilePath + ".old";
        Execute(path, """
            CREATE TABLE devices (
                id INTEGER PRIMARY KEY, mac TEXT UNIQUE, address TEXT NOT NULL, host_name TEXT, manufacturer TEXT,
                custom_name TEXT, first_seen INTEGER NOT NULL, last_seen INTEGER NOT NULL, is_online INTEGER NOT NULL);
            CREATE TABLE changes (
                id INTEGER PRIMARY KEY, time INTEGER NOT NULL, kind INTEGER NOT NULL,
                device_id INTEGER NOT NULL REFERENCES devices (id) ON DELETE CASCADE,
                address TEXT NOT NULL, details TEXT NOT NULL);
            CREATE INDEX changes_device ON changes (device_id);
            INSERT INTO devices VALUES (7, '00:00:00:00:00:0A', '10.0.0.1', NULL, NULL, 'Router', 1000, 2000, 1);
            INSERT INTO changes VALUES (1, 1000, 1, 7, '10.0.0.1', '');
            PRAGMA user_version = 1;
            """);

        new DeviceHistory(path); // Upgrading twice must be harmless.
        var history = new DeviceHistory(path);
        var device = Assert.Single(history.GetDevices());
        Assert.Equal((7, "Router", null), (device.Id, device.CustomName, device.Details));
        Assert.Equal("Router", Assert.Single(history.GetChanges(10)).DeviceName);
    }

    [Fact]
    public void Ignores_damaged_details()
    {
        Scan(Online(1, MacA));
        Scan(Online(1, MacA), Online(2, MacB));
        Execute(_file.FilePath, "UPDATE devices SET details = 'nonsense'");
        Assert.All(History.GetDevices(), device => Assert.Null(device.Details));
        Assert.Single(History.GetChanges(10));
    }

    private static void Execute(string path, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Fact]
    public void Refuses_files_it_does_not_understand()
    {
        Execute(_file.FilePath, "PRAGMA user_version = 99");

        Assert.Contains("newer version", Assert.Throws<SqliteException>(() => new DeviceHistory(_file.FilePath)).Message);

        var damaged = _file.FilePath + ".damaged";
        File.WriteAllText(damaged, new string('x', 5000));
        Assert.Throws<SqliteException>(() => new DeviceHistory(damaged));
    }
}
