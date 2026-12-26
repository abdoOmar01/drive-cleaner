using System.Windows;
using Cleaner.App.Elevation;
using Cleaner.App.Services;
using Cleaner.Core.Engine;
using Velopack;

namespace Cleaner.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Before anything else, so the administrator copy never runs updater, settings or window code.
        if (args is [ElevatedRunner.Switch, var pipe, var tasks])
            return ElevatedHelper.Run(pipe, tasks.Split(','));

        // Handles the installer's own calls. A waiting update goes in as the app closes, not here.
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();

        using var instance = new SingleInstance();
        if (!instance.IsFirst) { instance.ShowFirst(); return 0; }

        AppPaths.MoveOldFolder();
        var app = new App();
        CrashLog.Watch(app);
        app.InitializeComponent();
        if (args is ["--theme", var theme]) app.UseTheme(theme);
        instance.OnShow(() => app.Dispatcher.BeginInvoke(app.ShowMainWindow));
        return app.Run();
    }
}
