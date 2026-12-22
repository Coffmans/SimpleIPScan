using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Data.Common;
using System.Net;
using SimpleIPScan.Core.History;
using SimpleIPScan.Core.Identification;

namespace SimpleIPScan.Core.ViewModels;

/// <summary>The state and behavior of the main window, without any user interface code.</summary>
/// <remarks>Not thread-safe: use it from the UI thread only.</remarks>
public sealed class MainViewModel : ObservableObject
{
    private const int MaxChanges = 1000;

    private readonly Func<NetworkScanner> _createScanner;
    private readonly DeviceHistory? _history;
    private readonly Func<IDeviceIdentifier>? _createIdentifier;

    // Filled by the scan's threads and emptied by ShowPendingResults.
    private readonly ConcurrentQueue<ScanResult> _pending = new();
    private readonly List<uint> _order = [];
    private readonly List<ScanResult> _results = [];
    private readonly ConcurrentQueue<(IPAddress Address, DeviceDetails Details)> _pendingDetails = new();
    private readonly Dictionary<IPAddress, DeviceDetails> _details = [];

    private DeviceMatcher _matcher = new([]);

    private CancellationTokenSource? _cancellation;
    private bool _isCancelling;
    private bool _inBackground;
    private string _startAddress = "";
    private string _endAddress = "";
    private string _searchText = "";
    private bool _showUnused;
    private bool _identifyDevices = true;
    private string? _error;
    private string _statusText = "Ready to scan";
    private int _progressMaximum = 1;
    private int _onlineCount;
    private int _scannedCount;
    private int _progress;
    private DeviceViewModel? _selectedDevice;

    /// <param name="history">Where to remember devices, or null to forget them after each scan.</param>
    /// <param name="createIdentifier">How to take a closer look at devices, or null to never do so.</param>
    public MainViewModel(
        Func<NetworkScanner> createScanner, LocalSubnet? subnet,
        DeviceHistory? history = null, Func<IDeviceIdentifier>? createIdentifier = null)
    {
        _createIdentifier = createIdentifier;
        _createScanner = createScanner;
        _history = history;

        if (subnet is not null)
        {
            var (start, end) = subnet.SuggestedRange();
            _startAddress = start.ToString();
            _endAddress = end.ToString();
        }

        UseHistory(store =>
        {
            foreach (var device in store.GetDevices().OrderBy(device => IpRange.ToUInt32(device.Address)))
            {
                Devices.Add(new DeviceViewModel(device.Address, null, device, DeviceState.NotChecked, Rename));
            }

            LoadChanges(store);
        });
    }

    /// <summary>Raised when a different set of devices should be visible.</summary>
    public event EventHandler? FilterChanged;

    /// <summary>
    /// Every scanned address, used or not, in address order. Before the first scan, the remembered devices.
    /// </summary>
    public ObservableCollection<DeviceViewModel> Devices { get; } = [];

    /// <summary>What changed between scans, newest first.</summary>
    public ObservableCollection<ChangeViewModel> Changes { get; } = [];

    public string ChangesTitle => Changes.Count == 0 ? "Changes" : $"Changes ({Changes.Count:N0})";

    public string StartAddress { get => _startAddress; set => Set(ref _startAddress, value); }
    public string EndAddress { get => _endAddress; set => Set(ref _endAddress, value); }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value))
            {
                FilterChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public bool ShowUnused
    {
        get => _showUnused;
        set
        {
            if (Set(ref _showUnused, value))
            {
                FilterChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>Whether a scan also takes a closer look at the devices it finds.</summary>
    public bool IdentifyDevices { get => _identifyDevices; set => Set(ref _identifyDevices, value); }

    public DeviceViewModel? SelectedDevice
    {
        get => _selectedDevice;
        set => Set(ref _selectedDevice, value);
    }

    public string? Error { get => _error; private set => Set(ref _error, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public int ProgressMaximum { get => _progressMaximum; private set => Set(ref _progressMaximum, value); }
    public int Progress { get => _progress; private set => Set(ref _progress, value); }
    public int OnlineCount { get => _onlineCount; private set => Set(ref _onlineCount, value); }
    public int ScannedCount { get => _scannedCount; private set => Set(ref _scannedCount, value); }

    public bool IsScanning => _cancellation is not null;
    public bool IsIdle => !IsScanning;
    public bool CanScanOrCancel => !_isCancelling;
    public string ScanButtonText => IsScanning ? "Cancel" : "Scan";

    public bool IsVisible(DeviceViewModel device) =>
        (ShowUnused || device.State != DeviceState.Unused) &&
        (SearchText.Trim() is not { Length: > 0 } text || device.Contains(text));

    public void Cancel()
    {
        if (_cancellation is null || _isCancelling)
        {
            return;
        }

        _isCancelling = true;
        StatusText = "Cancelling...";
        OnPropertyChanged(nameof(CanScanOrCancel));
        _cancellation.Cancel();
    }

    public async Task ScanAsync()
    {
        if (IsScanning)
        {
            return;
        }

        if (!IpRange.TryCreate(StartAddress, EndAddress, out var range, out var error))
        {
            Error = error;
            return;
        }

        SelectedDevice = null;
        _order.Clear();
        Devices.Clear();
        OnlineCount = 0;
        await ScanAsync(range, inBackground: false);
    }

    /// <summary>
    /// Scans without disturbing the user: the list stays as it is until the scan is done,
    /// and then only shows the differences.
    /// </summary>
    /// <returns>What was recorded, or null if nothing was.</returns>
    public Task<RecordedScan?> ScanInBackgroundAsync(IpRange range) =>
        IsScanning ? Task.FromResult<RecordedScan?>(null) : ScanAsync(range, inBackground: true);

    private async Task<RecordedScan?> ScanAsync(IpRange range, bool inBackground)
    {
        Error = null;
        _inBackground = inBackground;
        _pending.Clear();
        _results.Clear();
        _pendingDetails.Clear();
        _details.Clear();
        ScannedCount = 0;
        Progress = 0;
        ProgressMaximum = range.Count;
        StatusText = inBackground ? "Scheduled scan is running..." : $"Scanning {range.Count:N0} addresses...";

        RecordedScan? recorded = null;
        using var cancellation = new CancellationTokenSource();
        SetCancellation(cancellation);
        UseHistory(store => _matcher = new DeviceMatcher(store.GetDevices()));
        try
        {
            // Task.Run keeps the scan's setup work from freezing the window.
            var summary = await Task.Run(() =>
                _createScanner().ScanAsync(range, _pending.Enqueue, cancellation.Token));

            ShowPendingResults();
            var identified = summary.Cancelled || await IdentifyAsync(cancellation.Token);

            StatusText = (inBackground ? $"Scheduled scan at {DateTime.Now:t}: " : "") +
                Describe(summary, range) + (identified ? "" : ". The closer look at devices was not finished");
            recorded = Finish(range, summary);
        }
        catch (Exception e)
        {
            ShowPendingResults();
            StatusText = "The scan stopped because of an error";
            Error = $"The scan could not be completed. {e.Message}";
        }
        finally
        {
            SetCancellation(null);
        }

        return recorded;
    }

    /// <summary>Moves finished results into <see cref="Devices"/>. Call this regularly during a scan.</summary>
    public void ShowPendingResults()
    {
        while (_pendingDetails.TryDequeue(out var found))
        {
            _details[found.Address] = found.Details;
            if (!_inBackground)
            {
                var row = Devices[_order.BinarySearch(IpRange.ToUInt32(found.Address))];
                row.AddDetails(found.Details);
            }

            Progress = _details.Count;
        }

        if (_pending.IsEmpty)
        {
            return;
        }

        var online = OnlineCount;
        while (_pending.TryDequeue(out var result))
        {
            _results.Add(result);
            if (_inBackground)
            {
                continue;
            }

            // Results arrive out of order, so insert each one in its place.
            var device = new DeviceViewModel(
                result.Address, result, _matcher.Find(result), StateWithoutHistory(result), Rename);
            var index = ~_order.BinarySearch(device.AddressSort);
            _order.Insert(index, device.AddressSort);
            Devices.Insert(index, device);

            if (device.IsOnline)
            {
                online++;
            }
        }

        OnlineCount = online;
        ScannedCount = _results.Count;
        Progress = _results.Count;
    }

    /// <returns>False if it was cancelled or failed.</returns>
    private async Task<bool> IdentifyAsync(CancellationToken cancellationToken)
    {
        var online = _results
            .Where(result => result.Status == HostStatus.Online)
            // Scheduled scans repeat often, so they do not bother devices that are known already.
            .Where(result => !_inBackground || _matcher.Find(result)?.Details is null)
            .OrderBy(result => IpRange.ToUInt32(result.Address))
            .ToList();
        if (_createIdentifier is null || !IdentifyDevices || online.Count == 0)
        {
            return true;
        }

        Progress = 0;
        ProgressMaximum = online.Count;
        if (!_inBackground)
        {
            StatusText = online.Count == 1 ? "Looking closer at 1 device..." : $"Looking closer at {online.Count:N0} devices...";
        }

        try
        {
            await Task.Run(() => _createIdentifier().IdentifyAsync(
                online, (address, details) => _pendingDetails.Enqueue((address, details)), cancellationToken));
        }
        catch (Exception e)
        {
            // The scan itself worked, so its results are still worth keeping.
            Error = $"Not all devices could be identified. {e.Message}";
        }

        ShowPendingResults();
        FilterChanged?.Invoke(this, EventArgs.Empty); // The search may match what was found.
        return _details.Count == online.Count;
    }

    /// <summary>Deletes a device from the history.</summary>
    public void Forget(DeviceViewModel device)
    {
        if (device.Known is not { } known || IsScanning)
        {
            return;
        }

        UseHistory(store =>
        {
            store.Forget(known.Id);

            foreach (var row in RowsFor(known.Id))
            {
                if (row.IsOnline)
                {
                    row.Update(null, DeviceState.Online);
                }
                else
                {
                    Devices.Remove(row);
                }
            }

            LoadChanges(store);
        });
    }

    private void Rename(DeviceViewModel device, string? name)
    {
        var id = device.Known!.Id;
        UseHistory(store =>
        {
            store.SetCustomName(id, name);
            foreach (var row in RowsFor(id))
            {
                row.Update(row.Known! with { CustomName = name }, row.State);
            }

            LoadChanges(store);
        });
    }

    // A device that answers at several addresses has several rows.
    private List<DeviceViewModel> RowsFor(long deviceId) =>
        Devices.Where(row => row.Known?.Id == deviceId).ToList();

    /// <summary>Saves the scan, and updates the list with what that shows about each device.</summary>
    private RecordedScan? Finish(IpRange range, ScanSummary summary)
    {
        var results = _results
            .Select(result => result with { Details = _details.GetValueOrDefault(result.Address) })
            .OrderBy(result => IpRange.ToUInt32(result.Address))
            .ToList();

        RecordedScan? scan = null;
        var saved = UseHistory(store =>
        {
            scan = store.RecordScan(range, results, summary.Cancelled);
            LoadChanges(store);
        });

        if (scan is null && saved)
        {
            // Probably a lost connection, so what the list says is still the best guess.
            StatusText += ". Nothing answered, so the history was not changed";
            return null;
        }

        ShowRows(results, scan);
        if (scan is not null)
        {
            StatusText += scan.IsFirstScan ? ". Later scans will show what changed" : Describe(scan.ChangeCounts);
        }

        return scan;
    }

    private void ShowRows(IReadOnlyCollection<ScanResult> results, RecordedScan? scan)
    {
        var offline = (scan?.Offline ?? [])
            .OrderByDescending(device => device.LastSeen)
            .ToLookup(device => device.Address);
        var oldRows = Devices.ToLookup(row => row.IpAddress);
        var scanned = results.Select(result => result.Address).ToHashSet();
        var rows = Devices.Where(row => !scanned.Contains(row.IpAddress)).ToList();

        foreach (var result in results)
        {
            var reusable = oldRows[result.Address].ToList();

            void Show(ScanResult? found, KnownDevice? known, DeviceState state)
            {
                // Keep using the row of the same device, so that it stays selected.
                var row = reusable.Find(old => old.Known?.Id == known?.Id) ?? reusable.Find(old => old.Known is null);
                if (row is null)
                {
                    row = new DeviceViewModel(result.Address, found, known, state, Rename);
                }
                else
                {
                    reusable.Remove(row);
                    row.Update(found, known, state);
                }

                rows.Add(row);
            }

            var missing = offline[result.Address].ToList();
            if (result.Status == HostStatus.Online)
            {
                var known = scan is null ? _matcher.Find(result) : scan.Online[result.Address];
                var isNew = known is not null && scan?.NewDeviceIds.Contains(known.Id) == true;
                Show(result, known, isNew ? DeviceState.New : DeviceState.Online);
            }
            else if (missing.Count == 0)
            {
                Show(result, null, StateWithoutHistory(result));
            }

            // Several devices may have used the same address at different times.
            foreach (var device in missing)
            {
                Show(result.Status == HostStatus.Online ? null : result, device, DeviceState.Offline);
            }
        }

        ReplaceRows(rows.OrderBy(row => row.AddressSort).ToList());
        OnlineCount = Devices.Count(row => row.IsOnline);
        FilterChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Makes the list equal to these rows, without touching the ones that stay.</summary>
    private void ReplaceRows(List<DeviceViewModel> rows)
    {
        var keep = rows.ToHashSet();
        for (var index = Devices.Count - 1; index >= 0; index--)
        {
            if (!keep.Contains(Devices[index]))
            {
                Devices.RemoveAt(index);
            }
        }

        var present = Devices.ToHashSet();
        for (var index = 0; index < rows.Count; index++)
        {
            if (index < Devices.Count && ReferenceEquals(Devices[index], rows[index]))
            {
                continue;
            }

            if (present.Contains(rows[index]))
            {
                Devices.Move(Devices.IndexOf(rows[index]), index);
            }
            else
            {
                Devices.Insert(index, rows[index]);
            }
        }
    }

    private static DeviceState StateWithoutHistory(ScanResult result) => result.Status switch
    {
        HostStatus.Online => DeviceState.Online,
        HostStatus.NameOnly => DeviceState.NameOnly,
        _ => DeviceState.Unused,
    };

    private void LoadChanges(DeviceHistory store)
    {
        Changes.Clear();
        foreach (var change in store.GetChanges(MaxChanges))
        {
            Changes.Add(new ChangeViewModel(change));
        }

        OnPropertyChanged(nameof(ChangesTitle));
    }

    /// <summary>Problems with the history file are shown, but never stop a scan.</summary>
    /// <returns>False if there is no history, or using it failed.</returns>
    private bool UseHistory(Action<DeviceHistory> action)
    {
        if (_history is null)
        {
            return false;
        }

        try
        {
            action(_history);
            return true;
        }
        catch (DbException e)
        {
            Error = $"The device history could not be used. {e.Message}";
            return false;
        }
    }

    private static string Describe(IReadOnlyDictionary<ChangeKind, int> changes)
    {
        if (changes.Count == 0)
        {
            return ". Nothing changed";
        }

        return ". " + string.Join(", ", changes.OrderBy(entry => entry.Key).Select(entry => entry.Key switch
        {
            ChangeKind.NewDevice => $"{entry.Value:N0} new",
            ChangeKind.CameOnline => $"{entry.Value:N0} came online",
            ChangeKind.WentOffline => $"{entry.Value:N0} went offline",
            ChangeKind.AddressChanged => $"{entry.Value:N0} changed address",
            _ => $"{entry.Value:N0} changed host name",
        }));
    }

    private void SetCancellation(CancellationTokenSource? cancellation)
    {
        _cancellation = cancellation;
        _isCancelling = false;
        OnPropertyChanged(nameof(IsScanning));
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(CanScanOrCancel));
        OnPropertyChanged(nameof(ScanButtonText));
    }

    private static string Describe(ScanSummary summary, IpRange range)
    {
        var text = summary.Cancelled
            ? $"Cancelled after {summary.Scanned:N0} of {range.Count:N0} addresses"
            : $"Scanned {summary.Scanned:N0} addresses in {summary.Elapsed.TotalSeconds:N1} seconds";

        return summary.NameLookupFailures > 0
            ? $"{text}. {summary.NameLookupFailures:N0} host name lookups failed"
            : text;
    }
}
