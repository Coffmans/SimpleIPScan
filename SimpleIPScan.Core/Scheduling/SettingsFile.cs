using System.Text.Json;

namespace SimpleIPScan.Core.Scheduling;

public sealed record Schedule(int IntervalMinutes, string StartAddress, string EndAddress, NetworkIdentity Network);

public sealed record AppSettings
{
    /// <summary>Null if there are no scheduled scans.</summary>
    public Schedule? Schedule { get; init; }

    /// <summary>Whether the user has been told that closing the window does not end the app.</summary>
    public bool TrayExplained { get; init; }
}

public sealed class SettingsFile(string path)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Reads the settings. A missing or damaged file gives the default settings.</summary>
    public AppSettings Load()
    {
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
            return settings.Schedule is null || IsUsable(settings.Schedule) ? settings : settings with { Schedule = null };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }

    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(settings, Options));
    }

    private static bool IsUsable(Schedule schedule) =>
        schedule.IntervalMinutes >= ScanScheduler.MinIntervalMinutes &&
        schedule.Network is not null &&
        IpRange.TryCreate(schedule.StartAddress, schedule.EndAddress, out _, out _);
}
