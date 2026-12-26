using System.Diagnostics;
using System.IO;
using Cleaner.App.Services;
using Cleaner.Core.Engine;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cleaner.App.ViewModels;

public sealed partial class AboutVm(Settings settings, Updater updater) : ObservableObject
{
    public string Version => $"Version {AppInfo.Version}";
    public Updater Updater { get; } = updater;

    /// <summary>Closes the app for the update. Set by the view, which may first have to stop a clean.</summary>
    public Action Restart { get; set; } = () => { };

    public bool AutoUpdate
    {
        get => settings.AutoUpdate;
        set { settings.AutoUpdate = value; settings.Save(); OnPropertyChanged(); }
    }

    [RelayCommand] private Task CheckForUpdates() => Updater.CheckAsync();
    [RelayCommand] private void RestartToUpdate() => Restart();
    [RelayCommand] private void OpenGitHub() => Open(AppInfo.Repository);
    [RelayCommand] private void OpenReleases() => Open(AppInfo.Repository + "/releases");
    [RelayCommand] private void OpenLicence() => Open(AppInfo.Repository + "/blob/main/LICENSE");
    [RelayCommand] private void ReportProblem() => Open(AppInfo.Repository + "/issues");

    [RelayCommand]
    private void OpenLogs()
    {
        Directory.CreateDirectory(AppPaths.Logs);
        Open(AppPaths.Logs);
    }

    private static void Open(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
}
