using System.Data.Common;
using System.Net;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SimpleIPScan.Core.Identification;

namespace SimpleIPScan.Core.History;

/// <summary>Remembers devices between scans, in a SQLite file.</summary>
/// <remarks>Failures are reported as <see cref="DbException"/>.</remarks>
public sealed class DeviceHistory
{
    private const int SchemaVersion = 2;

    private readonly string _connectionString;
    private readonly TimeProvider _time;

    /// <summary>Opens the history file, creating it if needed.</summary>
    public DeviceHistory(string path, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            DefaultTimeout = 5,
            Pooling = false, // Keeps the file free for backups while the app is idle.
        }.ToString();

        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var version = Convert.ToInt32(Command(connection, "PRAGMA user_version").ExecuteScalar());
        if (version > SchemaVersion)
        {
            throw new SqliteException("The device history was saved by a newer version of this app.", 1);
        }

        if (version < 1)
        {
            Command(connection, """
                CREATE TABLE devices (
                    id INTEGER PRIMARY KEY,
                    mac TEXT UNIQUE,
                    address TEXT NOT NULL,
                    host_name TEXT,
                    manufacturer TEXT,
                    custom_name TEXT,
                    first_seen INTEGER NOT NULL,
                    last_seen INTEGER NOT NULL,
                    is_online INTEGER NOT NULL
                );
                CREATE TABLE changes (
                    id INTEGER PRIMARY KEY,
                    time INTEGER NOT NULL,
                    kind INTEGER NOT NULL,
                    device_id INTEGER NOT NULL REFERENCES devices (id) ON DELETE CASCADE,
                    address TEXT NOT NULL,
                    details TEXT NOT NULL
                );
                CREATE INDEX changes_device ON changes (device_id);
                PRAGMA user_version = 1;
                """).ExecuteNonQuery();
        }

        if (version < 2)
        {
            Command(connection, """
                ALTER TABLE devices ADD COLUMN details TEXT;
                PRAGMA user_version = 2;
                """).ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public IReadOnlyList<KnownDevice> GetDevices()
    {
        using var connection = Open();
        return ReadDevices(connection);
    }

    /// <summary>The latest changes, newest first.</summary>
    public IReadOnlyList<DeviceChange> GetChanges(int limit)
    {
        using var connection = Open();
        using var command = Command(connection, """
            SELECT c.time, c.kind, c.device_id, COALESCE(
                d.custom_name,
                d.host_name,
                CASE WHEN json_valid(d.details) THEN json_extract(d.details, '$.Name') END,
                d.address), c.address, c.details
            FROM changes c JOIN devices d ON d.id = c.device_id
            ORDER BY c.id DESC LIMIT $limit
            """, ("$limit", limit));
        using var reader = command.ExecuteReader();

        var changes = new List<DeviceChange>();
        while (reader.Read())
        {
            changes.Add(new DeviceChange(
                DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(0)),
                (ChangeKind)reader.GetInt32(1),
                reader.GetInt64(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5)));
        }

        return changes;
    }

    /// <param name="name">The new name, or null to go back to the device's own name.</param>
    public void SetCustomName(long deviceId, string? name)
    {
        using var connection = Open();
        Command(connection, "UPDATE devices SET custom_name = $name WHERE id = $id",
            ("$name", name), ("$id", deviceId)).ExecuteNonQuery();
    }

    /// <summary>Deletes a device and its changes. It counts as new if it is ever seen again.</summary>
    public void Forget(long deviceId)
    {
        using var connection = Open();
        Command(connection, "DELETE FROM devices WHERE id = $id", ("$id", deviceId)).ExecuteNonQuery();
    }

    /// <summary>Saves a scan and works out what changed since the last one.</summary>
    /// <returns>Null if no device answered, which more likely means a lost connection than an empty network.</returns>
    public RecordedScan? RecordScan(IpRange range, IReadOnlyCollection<ScanResult> results, bool cancelled)
    {
        // Devices with a MAC address go first, as they are recognized with certainty.
        var online = results
            .Where(result => result.Status == HostStatus.Online)
            .OrderBy(result => result.MacAddress is null)
            .ThenBy(result => IpRange.ToUInt32(result.Address))
            .ToList();
        if (online.Count == 0)
        {
            return null;
        }

        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        var before = ReadDevices(connection);
        var matcher = new DeviceMatcher(before);
        var isFirstScan = before.Count == 0;
        var now = _time.GetUtcNow().ToUnixTimeSeconds();
        var idByAddress = new Dictionary<IPAddress, long>();
        var newIdByMac = new Dictionary<string, long>();
        var newIds = new HashSet<long>();
        var found = new Dictionary<long, (KnownDevice Device, List<ScanResult> Results)>();
        var counts = new Dictionary<ChangeKind, int>();

        void AddChange(ChangeKind kind, long deviceId, IPAddress address, string details)
        {
            if (isFirstScan)
            {
                return;
            }

            counts[kind] = counts.GetValueOrDefault(kind) + 1;
            Command(connection, """
                INSERT INTO changes (time, kind, device_id, address, details)
                VALUES ($time, $kind, $device, $address, $details)
                """,
                ("$time", now), ("$kind", (int)kind), ("$device", deviceId),
                ("$address", address.ToString()), ("$details", details)).ExecuteNonQuery();
        }

        foreach (var result in online)
        {
            var mac = result.MacAddress is { } address ? MacVendors.Format(address) : null;

            // One device can answer at several addresses.
            if (mac is not null && newIdByMac.TryGetValue(mac, out var id))
            {
                idByAddress[result.Address] = id;
                continue;
            }

            if (matcher.Find(result, found.Keys.ToHashSet()) is { } device)
            {
                idByAddress[result.Address] = device.Id;
                if (found.TryGetValue(device.Id, out var match))
                {
                    match.Results.Add(result);
                }
                else
                {
                    found[device.Id] = (device, [result]);

                    // The matcher does not know a MAC address that was only learned in this scan.
                    if (mac is not null && device.MacAddress is null)
                    {
                        newIdByMac[mac] = device.Id;
                    }
                }

                continue;
            }

            id = (long)Command(connection, """
                INSERT INTO devices (mac, address, host_name, manufacturer, details, first_seen, last_seen, is_online)
                VALUES ($mac, $address, $host, $manufacturer, $details, $now, $now, 1) RETURNING id
                """,
                ("$mac", mac), ("$address", result.Address.ToString()), ("$host", result.HostName),
                ("$manufacturer", result.Manufacturer), ("$details", ToJson(result.Details)),
                ("$now", now)).ExecuteScalar()!;
            idByAddress[result.Address] = id;
            newIds.Add(id);
            if (mac is not null)
            {
                newIdByMac[mac] = id;
            }

            AddChange(ChangeKind.NewDevice, id, result.Address, result.Manufacturer ?? "");
        }

        foreach (var (device, matches) in found.Values)
        {
            // Stay with the address the device had before, if it still answers there.
            var result = matches.Find(match => match.Address.Equals(device.Address)) ?? matches[0];

            if (!device.IsOnline)
            {
                AddChange(ChangeKind.CameOnline, device.Id, result.Address,
                    $"Last seen {device.LastSeen.ToLocalTime():g}");
            }

            if (!result.Address.Equals(device.Address))
            {
                AddChange(ChangeKind.AddressChanged, device.Id, result.Address, $"Was {device.Address}");
            }

            if (result.HostName is not null && device.HostName is not null &&
                !result.HostName.Equals(device.HostName, StringComparison.OrdinalIgnoreCase))
            {
                AddChange(ChangeKind.HostNameChanged, device.Id, result.Address,
                    $"Was {device.HostName}, now {result.HostName}");
            }

            // Details that were not found this time are kept from before.
            Command(connection, """
                UPDATE devices SET
                    mac = COALESCE($mac, mac),
                    address = $address,
                    host_name = COALESCE($host, host_name),
                    manufacturer = COALESCE($manufacturer, manufacturer),
                    details = COALESCE($details, details),
                    last_seen = $now,
                    is_online = 1
                WHERE id = $id
                """,
                ("$mac", result.MacAddress is { } mac ? MacVendors.Format(mac) : null),
                ("$address", result.Address.ToString()), ("$host", result.HostName),
                ("$manufacturer", result.Manufacturer),
                ("$details", ToJson(result.Details?.FilledFrom(device.Details))), ("$now", now), ("$id", device.Id)).ExecuteNonQuery();
        }

        // After a cancelled scan, a missing device may just not have been reached yet.
        var offline = cancelled
            ? []
            : before.Where(device => !found.ContainsKey(device.Id) && range.Contains(device.Address)).ToList();
        foreach (var device in offline.Where(device => device.IsOnline))
        {
            Command(connection, "UPDATE devices SET is_online = 0 WHERE id = $id", ("$id", device.Id)).ExecuteNonQuery();
            AddChange(ChangeKind.WentOffline, device.Id, device.Address,
                $"Last seen {device.LastSeen.ToLocalTime():g}");
        }

        var after = ReadDevices(connection).ToDictionary(device => device.Id);
        transaction.Commit();

        return new RecordedScan
        {
            IsFirstScan = isFirstScan,
            Online = idByAddress.ToDictionary(entry => entry.Key, entry => after[entry.Value]),
            Offline = offline.Select(device => after[device.Id]).ToList(),
            ChangeCounts = counts,
            NewDeviceIds = isFirstScan ? new HashSet<long>() : newIds,
        };
    }

    private static List<KnownDevice> ReadDevices(SqliteConnection connection)
    {
        using var command = Command(connection, """
            SELECT id, mac, address, host_name, manufacturer, custom_name, first_seen, last_seen, is_online, details
            FROM devices
            """);
        using var reader = command.ExecuteReader();

        var devices = new List<KnownDevice>();
        while (reader.Read())
        {
            string? Text(int column) => reader.IsDBNull(column) ? null : reader.GetString(column);

            devices.Add(new KnownDevice
            {
                Id = reader.GetInt64(0),
                MacAddress = Text(1),
                Address = IPAddress.Parse(reader.GetString(2)),
                HostName = Text(3),
                Manufacturer = Text(4),
                CustomName = Text(5),
                FirstSeen = DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(6)),
                LastSeen = DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(7)),
                IsOnline = reader.GetBoolean(8),
                Details = FromJson(Text(9)),
            });
        }

        return devices;
    }

    private static string? ToJson(DeviceDetails? details) =>
        details is null ? null : JsonSerializer.Serialize(details);

    private static DeviceDetails? FromJson(string? json)
    {
        try
        {
            return json is null ? null : JsonSerializer.Deserialize<DeviceDetails>(json);
        }
        catch (JsonException)
        {
            return null; // The next scan finds them again.
        }
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private static SqliteCommand Command(
        SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        // The connection's current transaction applies to every command on it.
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }
}
