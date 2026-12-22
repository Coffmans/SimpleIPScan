using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using SimpleIPScan.Core;
using SimpleIPScan.Core.Scheduling;
using SimpleIPScan.Core.ViewModels;

namespace SimpleIPScan.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly ScanScheduler _scheduler;
    private readonly ICollectionView _visibleDevices;
    private readonly DispatcherTimer _resultsTimer;

    public MainWindow(MainViewModel viewModel, ScanScheduler scheduler)
    {
        InitializeComponent();

        // Do not open larger than a small screen.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);

        _viewModel = viewModel;
        DataContext = viewModel;
        _scheduler = scheduler;
        ScheduleButton.DataContext = scheduler;

        _resultsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _resultsTimer.Tick += (_, _) => viewModel.ShowPendingResults();

        _visibleDevices = new ListCollectionView(viewModel.Devices)
        {
            Filter = item => viewModel.IsVisible((DeviceViewModel)item),
        };
        DeviceGrid.ItemsSource = _visibleDevices;
        _visibleDevices.CollectionChanged += (_, _) => UpdateEmptyMessage();
        viewModel.FilterChanged += (_, _) => _visibleDevices.Refresh();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.IsScanning))
            {
                // Scans can also be started by the schedule.
                _resultsTimer.IsEnabled = viewModel.IsScanning;
                UpdateEmptyMessage();
            }
        };
        UpdateEmptyMessage();

        ThemePicker.ItemsSource = Enum.GetValues<Theme>();
        ThemePicker.SelectedItem = ThemeSetting.Load();

        var find = new RoutedCommand();
        InputBindings.Add(new KeyBinding(find, Key.F, ModifierKeys.Control));
        CommandBindings.Add(new CommandBinding(find, (_, _) =>
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        }));
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Keep a name that is still being typed.
        SaveName(Keyboard.FocusedElement);
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _resultsTimer.Stop();
        _viewModel.Cancel();
        base.OnClosed(e);
    }

    private void UpdateEmptyMessage()
    {
        EmptyMessage.Visibility = _visibleDevices.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        EmptyMessage.Text =
            _viewModel.IsScanning ? "Looking for devices..."
            : _viewModel.Devices.Count == 0 ? "Press Scan to find the devices on your network."
            : "No devices to show. Try clearing the search, or show unused addresses.";
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsScanning)
        {
            _viewModel.Cancel();
        }
        else
        {
            await _viewModel.ScanAsync();
        }
    }

    private async void AddressBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await _viewModel.ScanAsync();
        }
    }

    private void Schedule_Click(object sender, RoutedEventArgs e) =>
        new ScheduleWindow(_scheduler, _viewModel.StartAddress, _viewModel.EndAddress) { Owner = this }.ShowDialog();

    private void ThemePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // The first selection only shows the current theme.
        if (IsLoaded && ThemePicker.SelectedItem is Theme theme)
        {
            ThemeSetting.Apply(theme);
            ThemeSetting.Save(theme);
        }
    }

    // A right-click does not normally select the row, so the menu could act on another device.
    private void DeviceGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var element = e.OriginalSource as DependencyObject;
        while (element is Visual and not DataGridRow)
        {
            element = VisualTreeHelper.GetParent(element);
        }

        DeviceGrid.SelectedItem = (element as DataGridRow)?.Item;
    }

    private void DeviceGrid_ContextMenuOpening(object sender, ContextMenuEventArgs e) =>
        e.Handled = _viewModel.SelectedDevice is null;

    private void OpenInBrowser_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedDevice is { } device)
        {
            Launch(new ProcessStartInfo(device.WebAddress) { UseShellExecute = true });
        }
    }

    private void RemoteDesktop_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedDevice is { } device)
        {
            Launch(new ProcessStartInfo("mstsc.exe", $"/v:{device.Address}") { UseShellExecute = true });
        }
    }

    private void NameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SaveName(sender);
        }
    }

    private static void SaveName(object? textBox) =>
        (textBox as TextBox)?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

    private void Forget_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedDevice is not { IsKnown: true } device)
        {
            return;
        }

        if (_viewModel.IsScanning)
        {
            MessageBox.Show(this, "Please wait for the scan to finish first.", Title);
            return;
        }

        var answer = MessageBox.Show(this,
            $"Forget \"{device.Title}\"?\n\nIts name and history will be deleted. If it is found again, it will count as a new device.",
            Title, MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK)
        {
            _viewModel.Forget(device);
        }
    }

    private void CopyAddress_Click(object sender, RoutedEventArgs e) => Copy(_viewModel.SelectedDevice?.Address);

    private void CopyMacAddress_Click(object sender, RoutedEventArgs e) => Copy(_viewModel.SelectedDevice?.MacAddress);

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var devices = _visibleDevices.Cast<DeviceViewModel>().ToList();
        if (devices.Count == 0)
        {
            MessageBox.Show(this, "There are no devices in the list to export.", Title);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "CSV file|*.csv",
            FileName = $"Devices {DateTime.Now:yyyy-MM-dd}.csv",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            // Excel needs the byte order mark to read the file as UTF-8.
            using var writer = new StreamWriter(dialog.FileName, append: false, new UTF8Encoding(true));
            CsvExport.Write(writer, devices);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError($"The file could not be saved.\n\n{ex.Message}");
        }
    }

    private void Launch(ProcessStartInfo start)
    {
        try
        {
            Process.Start(start)?.Dispose();
        }
        catch (Win32Exception ex)
        {
            ShowError($"That could not be opened.\n\n{ex.Message}");
        }
    }

    private void Copy(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        try
        {
            Clipboard.SetText(text);
        }
        catch (COMException)
        {
            ShowError("The clipboard is in use by another program. Please try again.");
        }
    }

    private void ShowError(string message) =>
        MessageBox.Show(this, message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
}
