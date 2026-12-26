using System.Windows;

namespace Cleaner.App;

public partial class App : Application
{
    public void ShowMainWindow()
    {
        if (MainWindow is not { } window) return;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    /// <summary>For checking the look without changing Windows settings: light or dark.</summary>
    public void UseTheme(string name)
    {
        ThemeMode = name == "dark" ? ThemeMode.Dark : ThemeMode.Light;
    }
}
