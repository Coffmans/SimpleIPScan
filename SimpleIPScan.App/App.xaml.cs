using System.ComponentModel;
using System.Data.Common;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using SimpleIPScan.Core;
using SimpleIPScan.Core.History;
using SimpleIPScan.Core.Identification;
using SimpleIPScan.Core.Scheduling;
using SimpleIPScan.Core.ViewModels;

namespace SimpleIPScan.App;

public partial class App : Application
{
    /// <summary>Where the app keeps its files, separately for each Windows user.</summary>
    public static readonly string DataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SimpleIPScan");

    private SingleInstance? _instance;
    private DispatcherTimer? _scheduleTimer;
    private MainViewModel? _viewModel;
    private MainWindow? _window;
    private ScanScheduler? _scheduler;
    private TrayIcon? _tray;

    internal bool IsTrayIconVisible => _tray?.IsVisible == true;

    private bool _isExiting;

    /// <summary>
    /// Tests set this, because WPF calls OnStartup even if the app is only created and never run.
    /// It keeps them away from the user's own history and settings.
    /// </summary>
    internal bool SkipStartup { get; init; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (SkipStartup)
        {
            return;
        }

        _instance = new SingleInstance("SimpleIPScan", () => Dispatcher.InvokeAsync(ShowWindow));
        if (!_instance.IsFirst)
        {
            _instance.ShowFirst();
            Shutdown();
            return;
        }

        // Closing the window does not always end the app.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        ThemeSetting.Apply(ThemeSetting.Load());

        var viewModel = new MainViewModel(
            NetworkScanner.CreateDefault,
            LocalNetwork.FindPrimary(LocalNetwork.GetSubnets()),
            OpenHistory(),
            DeviceIdentifier.CreateDefault);
        var settings = new SettingsFile(Path.Combine(DataFolder, "settings.json"));
        Start(viewModel, new ScanScheduler(viewModel, settings, FindNetworkAsync));

        if (!_scheduler!.IsEnabled || !e.Args.Contains(StartWithWindows.Argument))
        {
            ShowWindow();
        }
    }

    /// <summary>Connects the window, the schedule and the tray icon.</summary>
    internal MainWindow Start(MainViewModel viewModel, ScanScheduler scheduler)
    {
        _viewModel = viewModel;
        _scheduler = scheduler;
        _tray = new TrayIcon(ShowWindow, ScanNow, Quit) { IsVisible = scheduler.IsEnabled };
        _window = new MainWindow(viewModel, scheduler);
        _window.Closing += Window_Closing;
        _window.Closed += (_, _) => Shutdown();

        scheduler.PropertyChanged += (_, _) => _tray.IsVisible = scheduler.IsEnabled;
        scheduler.NewDevicesFound += (_, devices) =>
        {
            var (title, text) = ScanScheduler.DescribeNewDevices(devices);
            _tray.Notify(title, text);
        };

        _scheduleTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _scheduleTimer.Tick += async (_, _) => await scheduler.CheckAsync();
        _scheduleTimer.Start();
        return _window;
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _isExiting = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _scheduleTimer?.Stop();
        _tray?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_isExiting || !_scheduler!.IsEnabled)
        {
            return;
        }

        e.Cancel = true;
        _window!.Hide();
        if (_scheduler.ShouldExplainTray())
        {
            _tray!.Notify("Simple IP Scan is still running",
                "It keeps scanning as scheduled. Right-click its icon beside the clock to exit.");
        }
    }

    internal void ShowWindow()
    {
        if (_window is null || _isExiting)
        {
            return;
        }

        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        _window.Activate();
    }

    private async void ScanNow()
    {
        ShowWindow();
        await _viewModel!.ScanAsync();
    }

    private void Quit()
    {
        _isExiting = true;
        _window!.Close();
        Shutdown(); // The window may never have been opened.
    }

    private static Task<NetworkIdentity?> FindNetworkAsync() => Task.Run(() =>
    {
        var subnets = LocalNetwork.GetSubnets();
        return NetworkIdentity.FindAsync(subnets, new ArpProbe(subnets), CancellationToken.None);
    });

    private static DeviceHistory? OpenHistory()
    {
        var path = Path.Combine(DataFolder, "history.db");
        try
        {
            Directory.CreateDirectory(DataFolder);
            return new DeviceHistory(path);
        }
        catch (Exception e) when (e is DbException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(
                $"The device history could not be opened, so this session will not be saved.\n\n{path}\n\n{e.Message}",
                "Simple IP Scan", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }
}
