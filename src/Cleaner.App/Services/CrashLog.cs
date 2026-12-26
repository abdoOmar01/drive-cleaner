using System.IO;
using System.Windows;
using Cleaner.Core.Engine;

namespace Cleaner.App.Services;

internal static class CrashLog
{
    public static string File => Path.Combine(AppPaths.Root, "crash.log");

    public static void Watch(Application app)
    {
        app.DispatcherUnhandledException += (_, e) =>
        {
            Write(e.Exception);
            e.Handled = true;
            MessageBox.Show($"Drive Cleaner ran into a problem and has to close.\n\n{e.Exception.Message}\n\nDetails were saved to:\n{File}",
                "Drive Cleaner", MessageBoxButton.OK, MessageBoxImage.Error);
            app.Shutdown(1);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Write(e.ExceptionObject as Exception);
    }

    private static void Write(Exception? e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            // Only the latest crash is kept.
            System.IO.File.WriteAllText(File, $"{DateTime.Now:u}  Drive Cleaner {AppInfo.Version}  {Environment.OSVersion}\r\n\r\n{e}");
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }
}

internal static class AppInfo
{
    public const string Repository = "https://github.com/abdoOmar01/drive-cleaner";
    public static string Version { get; } = typeof(AppInfo).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "";
}
