using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Net.NetworkInformation;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SimpleIPScan.App;
using SimpleIPScan.Core;
using SimpleIPScan.Core.Identification;
using SimpleIPScan.Core.Scheduling;
using SimpleIPScan.Core.ViewModels;
using SimpleIPScan.Tests;

namespace SimpleIPScan.AppTests;

/// <summary>Opens the real window with a made-up network. Needs Windows.</summary>
public class MainWindowTests
{
    // Set this variable to a folder to keep pictures of the window.
    private static readonly string? ScreenshotFolder = Environment.GetEnvironmentVariable("SCREENSHOT_FOLDER");

    // One test, because a process can only ever have one WPF application.
    [Fact]
    public void Window_scans_filters_and_shows_details_in_both_themes() => RunOnUiThread(async () =>
    {
        var bindingErrors = new StringBuilder();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        PresentationTraceSources.DataBindingSource.Listeners.Add(new TextWriterTraceListener(new StringWriter(bindingErrors)));

        var app = new App.App { SkipStartup = true, ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        ThemeSetting.Apply(Theme.Light);

        var network = new FakeNetwork
        {
            Ping = (address, _) => Task.FromResult<TimeSpan?>(address switch
            {
                "192.168.1.1" => TimeSpan.Zero,
                "192.168.1.20" => TimeSpan.FromMilliseconds(14),
                "192.168.1.31" => TimeSpan.FromMilliseconds(3),
                _ => null,
            }),
            Mac = address => address switch
            {
                "192.168.1.1" => PhysicalAddress.Parse("00-00-00-12-34-56"),
                "192.168.1.20" => PhysicalAddress.Parse("DA-A1-19-12-34-56"),
                "192.168.1.44" => PhysicalAddress.Parse("00-55-DA-01-23-45"),
                _ => null,
            },
            Name = address => new HostNameResult(address switch
            {
                "192.168.1.1" => "router.home",
                "192.168.1.31" => "office-printer.home",
                "192.168.1.60" => "old-laptop.home",
                _ => null,
            }),
        };
        var identifier = new FakeIdentifier((address, _) => Task.FromResult(address switch
        {
            "192.168.1.1" => new DeviceDetails
            {
                Type = "Router", Model = "RT-9000", WebTitle = "RT-9000 login", OpenPorts = [53, 80, 443],
            },
            "192.168.1.20" => new DeviceDetails
            {
                Name = "Living-Room-iPad", Type = "iPhone or iPad", OpenPorts = [62078], Services = ["companion-link"],
            },
            "192.168.1.31" => new DeviceDetails { Type = "Printer", OpenPorts = [80, 9100], Services = ["ipp"] },
            _ => new DeviceDetails(),
        }));
        using var file = new TemporaryHistory();
        var model = new MainViewModel(() => new NetworkScanner(network, network, network), subnet: null, file.History,
            () => identifier)
        {
            StartAddress = "192.168.1.1",
            EndAddress = "192.168.1.254",
        };

        var scheduler = new ScanScheduler(
            model, new SettingsFile(file.FilePath + ".json"),
            () => Task.FromResult<NetworkIdentity?>(new NetworkIdentity("192.168.1.1", "AA")), file);
        var window = app.Start(model, scheduler);
        window.Topmost = true;
        window.Show();
        await Settle();
        Assert.Equal(Visibility.Visible, window.EmptyMessage.Visibility);
        Assert.InRange(window.ActualWidth, window.MinWidth, SystemParameters.WorkArea.Width);
        Capture(window, "1-empty");

        await model.ScanAsync();
        await Settle();
        Assert.Equal(5, window.DeviceGrid.Items.Count);
        Assert.Null(model.SelectedDevice);
        Assert.Equal(Visibility.Collapsed, window.EmptyMessage.Visibility);

        window.DeviceGrid.SelectedIndex = 0;
        await Settle();
        Assert.Equal("router.home", model.SelectedDevice?.Title);
        Assert.Equal(Visibility.Visible, window.DetailsPanel.Visibility);

        // Name the router by typing, then scan again a day later with some changes.
        var nameBox = Descendants(window.DetailsPanel).OfType<TextBox>().First();
        nameBox.Text = "Main router";
        nameBox.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Enter)
        {
            RoutedEvent = Keyboard.KeyDownEvent,
        });
        Assert.Equal("Main router", model.Devices[0].Name);

        file.Now += TimeSpan.FromDays(1);
        var (ping, mac) = (network.Ping, network.Mac);
        network.Ping = (address, token) =>
            address == "192.168.1.31" ? Task.FromResult<TimeSpan?>(null) : ping(address, token);
        network.Mac = address => address switch
        {
            "192.168.1.44" => null,
            "192.168.1.45" => mac("192.168.1.44"),
            "192.168.1.77" => PhysicalAddress.Parse("00-55-DA-11-23-45"),
            _ => mac(address),
        };
        await model.ScanAsync();
        await Settle();
        Assert.Equal(6, window.DeviceGrid.Items.Count);
        window.DeviceGrid.SelectedIndex = 0;
        await Settle();
        Capture(window, "2-light");

        Assert.Equal("Printer", model.Devices.Single(device => device.Address == "192.168.1.31").Type);

        ThemeSetting.Apply(Theme.Dark);
        window.DeviceGrid.SelectedIndex = 1;
        await Settle();
        Capture(window, "3-dark");

        var tabs = (TabControl)((TabItem)((FrameworkElement)window.DeviceGrid.Parent).Parent).Parent;
        tabs.SelectedIndex = 1;
        await Settle();
        Assert.Equal(3, window.ChangeGrid.Items.Count);
        Capture(window, "5-changes");
        tabs.SelectedIndex = 0;
        await Settle();

        model.SearchText = "printer";
        Assert.Single(window.DeviceGrid.Items); // Offline, but remembered
        Assert.Null(model.SelectedDevice); // The selected router is hidden, and nothing replaces it.
        model.SearchText = "";
        model.ShowUnused = true;
        Assert.Equal(254, window.DeviceGrid.Items.Count);

        model.ShowUnused = false;
        window.DeviceGrid.SelectedIndex = 0;
        var selected = model.SelectedDevice;

        // With a schedule, closing the window only hides it, and scans leave the list alone.
        Assert.False(app.IsTrayIconVisible);
        var dialog = new ScheduleWindow(scheduler, model.StartAddress, model.EndAddress) { Topmost = true };
        dialog.IntervalPicker.SelectedIndex = 3;
        dialog.Show();
        await Settle();
        Capture(dialog, "6-schedule");
        dialog.Close();

        Assert.Null(await scheduler.EnableAsync(60));
        Assert.True(app.IsTrayIconVisible);
        await Settle();
        Capture(window, "7-scheduled");
        window.Close();
        Assert.False(window.IsVisible);
        Assert.Single(app.Windows); // Only this one was ever opened.
        await scheduler.CheckAsync();
        Assert.StartsWith("Scheduled scan at", model.StatusText);
        app.ShowWindow();
        await Settle();
        Assert.True(window.IsVisible);
        Assert.Same(selected, model.SelectedDevice);
        Assert.Same(selected, window.DeviceGrid.SelectedItem);
        scheduler.Disable();
        Assert.False(app.IsTrayIconVisible);
        model.ShowUnused = true;

        model.EndAddress = "oops";
        await model.ScanAsync();
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        await Settle();
        Capture(window, "4-error-small");

        PresentationTraceSources.DataBindingSource.Flush();
        Assert.Equal("", bindingErrors.ToString());
        window.Close(); // Without a schedule, this also ends the app.
    });

    [Fact]
    public void A_second_copy_asks_the_first_to_show_itself()
    {
        var name = "SimpleIPScan-test-" + Guid.NewGuid();
        using var shown = new ManualResetEventSlim();
        using var first = new SingleInstance(name, shown.Set);
        using (var second = new SingleInstance(name, () => { }))
        {
            Assert.True(first.IsFirst);
            Assert.False(second.IsFirst);
            second.ShowFirst();
        }

        Assert.True(shown.Wait(TimeSpan.FromSeconds(10)));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (var descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    private static Task Settle() => Task.Delay(700);

    private static void Capture(Window window, string name)
    {
        if (ScreenshotFolder is null)
        {
            return;
        }

        var origin = window.PointToScreen(new Point(0, 0));
        var content = (FrameworkElement)window.Content;
        var scale = PresentationSource.FromVisual(window)!.CompositionTarget.TransformToDevice.M11;
        using var bitmap = new System.Drawing.Bitmap(
            (int)((content.ActualWidth + content.Margin.Left + content.Margin.Right) * scale),
            (int)((content.ActualHeight + content.Margin.Top + content.Margin.Bottom) * scale));
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen((int)origin.X, (int)origin.Y, 0, 0, bitmap.Size);
        }

        Directory.CreateDirectory(ScreenshotFolder);
        bitmap.Save(Path.Combine(ScreenshotFolder, name + ".png"), ImageFormat.Png);
    }

    private static void RunOnUiThread(Func<Task> test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.UnhandledException += (_, e) =>
            {
                failure ??= e.Exception;
                e.Handled = true;
                dispatcher.InvokeShutdown();
            };
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await test();
                }
                catch (Exception e)
                {
                    failure ??= e;
                }
                finally
                {
                    dispatcher.InvokeShutdown();
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "The window test did not finish.");

        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        }
    }
}
