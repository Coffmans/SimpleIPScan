using System.Collections.Concurrent;
using System.Collections.ObjectModel;

namespace SimpleIPScan.Core.ViewModels;

/// <summary>The state and behavior of the main window, without any user interface code.</summary>
/// <remarks>Not thread-safe: use it from the UI thread only.</remarks>
public sealed class MainViewModel : ObservableObject
{
    private readonly Func<NetworkScanner> _createScanner;

    // Filled by the scan's threads and emptied by ShowPendingResults.
    private readonly ConcurrentQueue<ScanResult> _pending = new();
    private readonly List<uint> _order = [];

    private CancellationTokenSource? _cancellation;
    private bool _isCancelling;
    private string _startAddress = "";
    private string _endAddress = "";
    private string _searchText = "";
    private bool _showUnused;
    private string? _error;
    private string _statusText = "Ready to scan";
    private int _progressMaximum = 1;
    private int _onlineCount;
    private DeviceViewModel? _selectedDevice;

    public MainViewModel(Func<NetworkScanner> createScanner, LocalSubnet? subnet)
    {
        _createScanner = createScanner;

        if (subnet is not null)
        {
            var (start, end) = subnet.SuggestedRange();
            _startAddress = start.ToString();
            _endAddress = end.ToString();
        }
    }

    /// <summary>Raised when a different set of devices should be visible.</summary>
    public event EventHandler? FilterChanged;

    /// <summary>Every scanned address, used or not, in address order.</summary>
    public ObservableCollection<DeviceViewModel> Devices { get; } = [];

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

    public DeviceViewModel? SelectedDevice
    {
        get => _selectedDevice;
        set => Set(ref _selectedDevice, value);
    }

    public string? Error { get => _error; private set => Set(ref _error, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public int ProgressMaximum { get => _progressMaximum; private set => Set(ref _progressMaximum, value); }
    public int OnlineCount { get => _onlineCount; private set => Set(ref _onlineCount, value); }
    public int ScannedCount => Devices.Count;

    public bool IsScanning => _cancellation is not null;
    public bool IsIdle => !IsScanning;
    public bool CanScanOrCancel => !_isCancelling;
    public string ScanButtonText => IsScanning ? "Cancel" : "Scan";

    public bool IsVisible(DeviceViewModel device) =>
        (ShowUnused || device.Status != HostStatus.NotFound) &&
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
        Devices.Clear();
        OnlineCount = 0;
        ProgressMaximum = range.Count;
        OnPropertyChanged(nameof(ScannedCount));
        StatusText = $"Scanning {range.Count:N0} addresses...";

        using var cancellation = new CancellationTokenSource();
        SetCancellation(cancellation);
        try
        {
            // Task.Run keeps the scan's setup work from freezing the window.
            var summary = await Task.Run(() =>
                _createScanner().ScanAsync(range, _pending.Enqueue, cancellation.Token));

            ShowPendingResults();
            StatusText = Describe(summary, range);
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
        if (_pending.IsEmpty)
        {
            return;
        }

        var online = OnlineCount;
        while (_pending.TryDequeue(out var result))
        {
            // Results arrive out of order, so insert each one in its place.
            var device = new DeviceViewModel(result);
            var index = ~_order.BinarySearch(device.AddressSort);
            _order.Insert(index, device.AddressSort);
            Devices.Insert(index, device);

            if (device.IsOnline)
            {
                online++;
            }
        }

        OnlineCount = online;
        OnPropertyChanged(nameof(ScannedCount));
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
