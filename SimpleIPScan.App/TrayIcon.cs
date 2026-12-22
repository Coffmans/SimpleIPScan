using Forms = System.Windows.Forms;

namespace SimpleIPScan.App;

/// <summary>The icon beside the clock, shown while scans are scheduled.</summary>
/// <remarks>WPF has no tray icon of its own, so this uses the one from Windows Forms.</remarks>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu = new();

    public TrayIcon(Action open, Action scan, Action exit)
    {
        _menu.Items.Add("Open", null, (_, _) => open());
        _menu.Items.Add("Scan now", null, (_, _) => scan());
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add("Exit", null, (_, _) => exit());

        using var stream = System.Windows.Application.GetResourceStream(
            new Uri("pack://application:,,,/SimpleIPScan;component/App.ico")).Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Simple IP Scan",
            ContextMenuStrip = _menu,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                open();
            }
        };
        _icon.BalloonTipClicked += (_, _) => open();
    }

    public bool IsVisible
    {
        get => _icon.Visible;
        set => _icon.Visible = value;
    }

    /// <summary>Shows a Windows notification. Clicking it opens the window.</summary>
    public void Notify(string title, string text)
    {
        if (IsVisible)
        {
            _icon.ShowBalloonTip(10_000, title, text, Forms.ToolTipIcon.Info);
        }
    }

    public void Dispose()
    {
        // Without hiding it first, the icon would stay until the mouse moves over it.
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }
}
