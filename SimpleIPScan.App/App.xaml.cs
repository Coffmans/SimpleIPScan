using System.Windows;
using SimpleIPScan.Core;
using SimpleIPScan.Core.ViewModels;

namespace SimpleIPScan.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ThemeSetting.Apply(ThemeSetting.Load());

        var subnet = LocalNetwork.FindPrimary(LocalNetwork.GetSubnets());
        new MainWindow(new MainViewModel(NetworkScanner.CreateDefault, subnet)).Show();
    }
}
