using System.Windows;
using Cleaner.App.Elevation;

namespace Cleaner.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is [ElevatedRunner.Switch, var pipe, var tasks])
            return ElevatedHelper.Run(pipe, tasks.Split(','));

        var app = new App();
        app.InitializeComponent();
        if (args is ["--theme", var theme])
            app.ThemeMode = theme == "dark" ? ThemeMode.Dark : ThemeMode.Light;
        return app.Run();
    }
}
