using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net.NetworkInformation;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using SimpleIPScan.App;
using SimpleIPScan.Core;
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

        var app = new App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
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
        var model = new MainViewModel(() => new NetworkScanner(network, network, network), subnet: null)
        {
            StartAddress = "192.168.1.1",
            EndAddress = "192.168.1.254",
        };

        var window = new MainWindow(model) { Topmost = true };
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
        Capture(window, "2-light");

        ThemeSetting.Apply(Theme.Dark);
        await Settle();
        Capture(window, "3-dark");

        model.SearchText = "printer";
        Assert.Single(window.DeviceGrid.Items);
        Assert.Null(model.SelectedDevice); // The selected router is hidden, and nothing replaces it.
        model.SearchText = "";
        model.ShowUnused = true;
        Assert.Equal(254, window.DeviceGrid.Items.Count);

        model.EndAddress = "oops";
        await model.ScanAsync();
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        await Settle();
        Capture(window, "4-error-small");

        window.Close();
        PresentationTraceSources.DataBindingSource.Flush();
        Assert.Equal("", bindingErrors.ToString());
    });

    private static Task Settle() => Task.Delay(700);

    private static void Capture(Window window, string name)
    {
        if (ScreenshotFolder is null)
        {
            return;
        }

        var origin = window.PointToScreen(new System.Windows.Point(0, 0));
        var content = (FrameworkElement)window.Content;
        var scale = PresentationSource.FromVisual(window)!.CompositionTarget.TransformToDevice.M11;
        using var bitmap = new Bitmap(
            (int)((content.ActualWidth + content.Margin.Left + content.Margin.Right) * scale),
            (int)((content.ActualHeight + content.Margin.Top + content.Margin.Bottom) * scale));
        using (var graphics = Graphics.FromImage(bitmap))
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
