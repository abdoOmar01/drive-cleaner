using System.IO;
using System.Net.Http;
using System.Windows.Threading;
using Cleaner.Core.Engine;
using CommunityToolkit.Mvvm.ComponentModel;
using Velopack;
using Velopack.Exceptions;
using Velopack.Sources;

namespace Cleaner.App.Services;

public enum UpdateState
{
    /// <summary>From a zip or a developer build: there is no installer around it that could replace it.</summary>
    NotInstalled,
    Idle, Checking, Downloading, Ready, UpToDate, Failed,
}

/// <summary>
/// Updates an installed copy from its GitHub releases (with Velopack). Looks about once a day and downloads in
/// the background. The update goes in as the app closes, never while it is open.
/// </summary>
public sealed partial class Updater : ObservableObject
{
    /// <summary>For testing: a folder with packages, used instead of GitHub.</summary>
    private static readonly string? TestSource = Environment.GetEnvironmentVariable("DRIVECLEANER_UPDATE_SOURCE") is { Length: > 0 } s ? s : null;
    private static string LastCheckFile => Path.Combine(AppPaths.Root, "last-update-check");

    private readonly Settings _settings;
    private readonly UpdateManager? _manager;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(TestSource is null ? 20 : 2) };
    private VelopackAsset? _ready;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text), nameof(CanCheck), nameof(IsReady), nameof(IsInstalled))]
    public partial UpdateState State { get; private set; } = UpdateState.NotInstalled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text))]
    public partial int Progress { get; private set; }

    private string? _version, _error;

    public Updater(Settings settings)
    {
        _settings = settings;
        var manager = TestSource is null ? new UpdateManager(new GithubSource(AppInfo.Repository, null, false)) : new UpdateManager(TestSource);
        if (!manager.IsInstalled || manager.IsPortable) return;
        _manager = manager;
        State = UpdateState.Idle;
        // Downloaded last time but not put in, for example because Windows shut down.
        if (manager.UpdatePendingRestart is { } waiting) SetReady(waiting);
    }

    public bool IsInstalled => State != UpdateState.NotInstalled;
    public bool IsReady => State == UpdateState.Ready;
    public bool CanCheck => State is UpdateState.Idle or UpdateState.UpToDate or UpdateState.Failed;

    public string Text => State switch
    {
        UpdateState.NotInstalled => "This copy does not update itself. New versions are on GitHub.",
        UpdateState.Checking => "Looking for updates…",
        UpdateState.Downloading => $"Downloading version {_version}… {Progress}%",
        UpdateState.Ready => $"Version {_version} is ready. It goes in when you close the app.",
        UpdateState.UpToDate => "You have the latest version.",
        UpdateState.Failed => $"Could not update. {_error}",
        _ => "Updates come from GitHub.",
    };

    public void Start()
    {
        if (_manager is null) return;
        _timer.Tick += (_, _) =>
        {
            _timer.Interval = TimeSpan.FromHours(1); // a failed check is tried again at the next one
            bool due = TestSource is not null || !File.Exists(LastCheckFile) || DateTime.UtcNow - File.GetLastWriteTimeUtc(LastCheckFile) > TimeSpan.FromHours(20);
            if (_settings.AutoUpdate && due && CanCheck) _ = CheckAsync();
        };
        _timer.Start();
    }

    /// <summary>Looks for a newer version and downloads it. Problems only show on the About page.</summary>
    public async Task CheckAsync()
    {
        if (_manager is null || !CanCheck) return;
        State = UpdateState.Checking;
        try
        {
            var update = await _manager.CheckForUpdatesAsync();
            Directory.CreateDirectory(AppPaths.Root);
            await File.WriteAllTextAsync(LastCheckFile, "");
            if (update is null) { State = UpdateState.UpToDate; return; }

            _version = update.TargetFullRelease.Version.ToString();
            Progress = 0;
            State = UpdateState.Downloading;
            IProgress<int> progress = new Progress<int>(p => Progress = p); // back on this thread
            await _manager.DownloadUpdatesAsync(update, progress.Report); // checks what it downloaded
            SetReady(update.TargetFullRelease);
        }
        catch (Exception e)
        {
            // Any problem here just means staying on this version.
            _error = e switch
            {
                HttpRequestException or TaskCanceledException => "GitHub could not be reached.",
                ChecksumFailedException => "The download was damaged, so it was not used.",
                AcquireLockFailedException => "Another update is already running.",
                _ => e.Message,
            };
            State = UpdateState.Failed;
        }
    }

    private void SetReady(VelopackAsset asset)
    {
        _ready = asset;
        _version = asset.Version.ToString();
        State = UpdateState.Ready;
    }

    /// <summary>The app is closing: the installer waits until it has gone, then replaces it.</summary>
    /// <param name="restart">The user asked for the update now. Otherwise it only goes in if updates are automatic.</param>
    public void InstallOnExit(bool restart)
    {
        if (_manager is null || _ready is null || (!restart && !_settings.AutoUpdate)) return;
        try { _manager.WaitExitThenApplyUpdates(_ready, silent: true, restart); }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
}
