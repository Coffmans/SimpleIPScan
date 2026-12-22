using SimpleIPScan.Core.History;
using SimpleIPScan.Core.ViewModels;

namespace SimpleIPScan.Core.Scheduling;

/// <summary>Repeats a scan while the app is running, but only on the network it was set up for.</summary>
/// <remarks>Not thread-safe: use it from the UI thread only.</remarks>
public sealed class ScanScheduler : ObservableObject
{
    public const int MinIntervalMinutes = 5;

    private readonly MainViewModel _viewModel;
    private readonly SettingsFile _file;
    private readonly Func<Task<NetworkIdentity?>> _findNetwork;
    private readonly TimeProvider _time;

    private AppSettings _settings;
    private DateTimeOffset _nextScan;
    private bool _isBusy;

    /// <param name="findNetwork">Finds the network this computer is connected to at the moment.</param>
    public ScanScheduler(
        MainViewModel viewModel, SettingsFile file, Func<Task<NetworkIdentity?>> findNetwork, TimeProvider? time = null)
    {
        _viewModel = viewModel;
        _file = file;
        _findNetwork = findNetwork;
        _time = time ?? TimeProvider.System;
        _settings = file.Load();
        _nextScan = _time.GetUtcNow();
    }

    /// <summary>Raised after a scheduled scan that found devices never seen before.</summary>
    public event EventHandler<IReadOnlyList<KnownDevice>>? NewDevicesFound;

    public Schedule? Schedule => _settings.Schedule;
    public bool IsEnabled => Schedule is not null;

    public string ButtonText => Schedule is null ? "Schedule..." : $"Scans {Describe(Schedule.IntervalMinutes)}";

    /// <summary>Whether to explain now that the app keeps running. True only once.</summary>
    public bool ShouldExplainTray()
    {
        if (_settings.TrayExplained)
        {
            return false;
        }

        TrySave(_settings with { TrayExplained = true });
        return true;
    }

    /// <summary>Schedules scans of the addresses in the window, on the current network.</summary>
    /// <returns>What went wrong, or null.</returns>
    public async Task<string?> EnableAsync(int intervalMinutes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(intervalMinutes, MinIntervalMinutes);

        if (!IpRange.TryCreate(_viewModel.StartAddress, _viewModel.EndAddress, out var range, out var error))
        {
            return error;
        }

        if (await _findNetwork() is not { } network)
        {
            return "This computer is not connected to a network.";
        }

        error = TrySave(_settings with
        {
            Schedule = new Schedule(intervalMinutes, range.Start.ToString(), range.End.ToString(), network),
        });
        _nextScan = _time.GetUtcNow();
        return error;
    }

    /// <returns>What went wrong, or null.</returns>
    public string? Disable() => TrySave(_settings with { Schedule = null });

    /// <summary>Starts a scan if it is time for one. Call this about once a minute.</summary>
    public async Task CheckAsync()
    {
        if (Schedule is not { } schedule || _isBusy || _viewModel.IsScanning || _time.GetUtcNow() < _nextScan)
        {
            return;
        }

        _isBusy = true;
        try
        {
            // On another network this tries again at the next check, so a scan follows soon after coming home.
            if (!schedule.Network.Matches(await _findNetwork()) ||
                !IpRange.TryCreate(schedule.StartAddress, schedule.EndAddress, out var range, out _) ||
                _viewModel.IsScanning)
            {
                return;
            }

            var recorded = await _viewModel.ScanInBackgroundAsync(range);

            // Counted from the end, so that slow scans do not follow each other without a break.
            _nextScan = _time.GetUtcNow().AddMinutes(schedule.IntervalMinutes);

            var newDevices = recorded?.Online.Values
                .Where(device => recorded.NewDeviceIds.Contains(device.Id))
                .DistinctBy(device => device.Id)
                .ToList();
            if (newDevices is { Count: > 0 })
            {
                NewDevicesFound?.Invoke(this, newDevices);
            }
        }
        finally
        {
            _isBusy = false;
        }
    }

    public static string Describe(int minutes) => minutes switch
    {
        60 => "every hour",
        1440 => "every day",
        _ when minutes % 60 == 0 => $"every {minutes / 60} hours",
        _ => $"every {minutes} minutes",
    };

    /// <summary>The text of an alert about new devices.</summary>
    public static (string Title, string Text) DescribeNewDevices(IReadOnlyList<KnownDevice> devices)
    {
        const int shown = 3;

        static string Describe(KnownDevice device)
        {
            var name = device.HostName ?? device.Details?.Name;
            var kind = device.Details?.Type
                ?? (device.Manufacturer == MacVendors.PrivateAddress ? null : device.Manufacturer);
            var extra = string.Join(", ", new[] { name is null ? null : device.Address.ToString(), kind }.OfType<string>());
            return (name ?? device.Address.ToString()) + (extra.Length > 0 ? $" ({extra})" : "");
        }

        var lines = devices.Take(shown).Select(Describe).ToList();
        if (devices.Count > shown)
        {
            lines.Add($"and {devices.Count - shown} more");
        }

        return (
            devices.Count == 1 ? "New device on your network" : $"{devices.Count} new devices on your network",
            string.Join("\n", lines));
    }

    private string? TrySave(AppSettings settings)
    {
        // The settings apply to this run even if they cannot be saved.
        _settings = settings;
        OnPropertyChanged(nameof(Schedule));
        OnPropertyChanged(nameof(IsEnabled));
        OnPropertyChanged(nameof(ButtonText));

        try
        {
            _file.Save(settings);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"The settings could not be saved, so they only last until the app is closed. {e.Message}";
        }
    }
}
