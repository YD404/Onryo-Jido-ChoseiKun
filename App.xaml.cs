using System.Windows;
using AutoDuck.Models;
using AutoDuck.UI;
using Wpf.Ui.Appearance;

namespace AutoDuck;

public partial class App : System.Windows.Application
{
    private TrayApplicationContext? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ApplicationThemeManager.ApplySystemTheme();

        var config = ConfigStore.Load();
        ConfigStore.Save(config);

        _tray = new TrayApplicationContext(config, Dispatcher, Shutdown);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _tray = null;
        base.OnExit(e);
    }
}
