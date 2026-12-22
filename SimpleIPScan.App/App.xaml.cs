using System.Data.Common;
using System.IO;
using System.Windows;
using SimpleIPScan.Core;
using SimpleIPScan.Core.History;
using SimpleIPScan.Core.Identification;
using SimpleIPScan.Core.ViewModels;

namespace SimpleIPScan.App;

public partial class App : Application
{
    /// <summary>Where the app keeps its files, separately for each Windows user.</summary>
    public static readonly string DataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SimpleIPScan");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ThemeSetting.Apply(ThemeSetting.Load());

        var subnet = LocalNetwork.FindPrimary(LocalNetwork.GetSubnets());
        var viewModel = new MainViewModel(
            NetworkScanner.CreateDefault, subnet, OpenHistory(), DeviceIdentifier.CreateDefault);
        new MainWindow(viewModel).Show();
    }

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
