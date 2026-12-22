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

        Error = null;
        SelectedDevice = null;
        _pending.Clear();
        _order.Clear();
        _results.Clear();
        _pendingDetails.Clear();
        _details.Clear();
        Devices.Clear();
        OnlineCount = 0;
        ScannedCount = 0;
        Progress = 0;
        ProgressMaximum = range.Count;
        StatusText = $"Scanning {range.Count:N0} addresses...";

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

            StatusText = Describe(summary, range) + (identified ? "" : ". The closer look at devices was not finished");
            UseHistory(store => Record(store, range, summary));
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
    }

    /// <summary>Moves finished results into <see cref="Devices"/>. Call this regularly during a scan.</summary>
    public void ShowPendingResults()
    {
        while (_pendingDetails.TryDequeue(out var found))
        {
            _details[found.Address] = found.Details;
            var row = Devices[_order.BinarySearch(IpRange.ToUInt32(found.Address))];
            row.AddDetails(found.Details);
            Progress = _details.Count;
        }

        if (_pending.IsEmpty)
        {
            return;
        }

        var online = OnlineCount;
        while (_pending.TryDequeue(out var result))
        {
            var state = result.Status switch
            {
                HostStatus.Online => DeviceState.Online,
                HostStatus.NameOnly => DeviceState.NameOnly,
                _ => DeviceState.Unused,
            };
            var device = new DeviceViewModel(result.Address, result, _matcher.Find(result), state, Rename);

            // Results arrive out of order, so insert each one in its place.
            _results.Add(result);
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
            .OrderBy(result => IpRange.ToUInt32(result.Address))
            .ToList();
        if (_createIdentifier is null || !IdentifyDevices || online.Count == 0)
        {
            return true;
        }

        Progress = 0;
        ProgressMaximum = online.Count;
        StatusText = online.Count == 1 ? "Looking closer at 1 device..." : $"Looking closer at {online.Count:N0} devices...";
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

    private void Record(DeviceHistory store, IpRange range, ScanSummary summary)
    {
        var results = _results
            .Select(result => result with { Details = _details.GetValueOrDefault(result.Address) })
            .ToList();
        if (store.RecordScan(range, results, summary.Cancelled) is not { } scan)
        {
            StatusText += ". Nothing answered, so the history was not changed";
            return;
        }

        var offline = scan.Offline
            .OrderByDescending(device => device.LastSeen)
            .ToLookup(device => IpRange.ToUInt32(device.Address));

        // Backwards, so that adding rows does not move the ones still to do.
        for (var index = Devices.Count - 1; index >= 0; index--)
        {
            var row = Devices[index];
            var missing = offline[row.AddressSort].ToList();

            if (row.IsOnline)
            {
                var known = scan.Online[row.IpAddress];
                row.Update(known, scan.NewDeviceIds.Contains(known.Id) ? DeviceState.New : DeviceState.Online);
            }
            else if (missing.Count > 0)
            {
                row.Update(missing[0], DeviceState.Offline);
                missing.RemoveAt(0);
            }

            // Several devices may have used the same address at different times.
            foreach (var device in missing)
            {
                Devices.Insert(index + 1, new DeviceViewModel(device.Address, null, device, DeviceState.Offline, Rename));
            }
        }

        // Rows that were unused may now show a remembered device.
        FilterChanged?.Invoke(this, EventArgs.Empty);
        LoadChanges(store);
        StatusText += scan.IsFirstScan
            ? ". Later scans will show what changed"
            : Describe(scan.ChangeCounts);
    }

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
    private void UseHistory(Action<DeviceHistory> action)
    {
        if (_history is null)
        {
            return;
        }

        try
        {
            action(_history);
        }
        catch (DbException e)
        {
            Error = $"The device history could not be used. {e.Message}";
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
