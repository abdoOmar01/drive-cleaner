using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Cleaner.App.Services;
using Cleaner.App.ViewModels;
using Cleaner.Core.Engine;
using Cleaner.Core.Safety;

namespace Cleaner.App.Views;

public sealed class MainVm
{
    public DrivesVm Drives { get; } = new();
    public CleanupVm Cleanup { get; }
    public ExplorerVm Explorer { get; }
    public AboutVm About { get; }

    public MainVm()
    {
        var settings = Settings.Load(AppPaths.Settings);
        Cleanup = new(Drives, settings);
        Explorer = new(Drives);
        About = new(settings, new Updater(settings));
    }
}

public partial class MainWindow : Window
{
    private readonly MainVm _vm = new();
    private readonly DispatcherTimer _drivesChanged = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _mayClose, _restart;

    public MainWindow()
    {
        InitializeComponent();
        // Large scaling leaves less room than the usual size needs.
        Width = Math.Max(MinWidth, Math.Min(Width, SystemParameters.WorkArea.Width));
        Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height));
        DataContext = _vm;
        _vm.Cleanup.Confirm = items => ConfirmWindow.AskClean(this, items);
        _vm.Explorer.Confirm = (row, warning) => ConfirmWindow.AskRecycle(this, row, warning);
        _vm.Explorer.Owner = () => new WindowInteropHelper(this).Handle;
        _vm.About.Restart = () => { _restart = true; Close(); };
        _drivesChanged.Tick += OnDrivesChanged;
        Activated += (_, _) => _vm.Cleanup.CheckBlocked();
        Application.Current.SessionEnding += (_, _) => { _mayClose = true; _ = _vm.Cleanup.StopAndFinishAsync(); };
        Loaded += (_, _) =>
        {
            _vm.Cleanup.ScanCommand.Execute(null); // reads only
            _vm.About.Updater.Start();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WindowMessage);
    }

    private IntPtr WindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int deviceChange = 0x219, arrived = 0x8000, removed = 0x8004;
        if (message == deviceChange && (int)wParam is arrived or removed)
        {
            // Several messages arrive for one drive, and it takes a moment to become ready.
            _drivesChanged.Stop();
            _drivesChanged.Start();
        }
        return IntPtr.Zero;
    }

    private async void OnDrivesChanged(object? sender, EventArgs e)
    {
        if (_vm.Cleanup.IsBusy || _vm.Explorer.IsBusy) return; // tries again in a second
        _drivesChanged.Stop();
        if (!_vm.Drives.Update()) return;
        await Task.Run(PathGuard.Refresh);
        _vm.Explorer.UpdateDrives();
        await _vm.Cleanup.UpdateDrivesAsync();
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_vm.Explorer.StopCommand.CanExecute(null)) _vm.Explorer.StopCommand.Execute(null);
        if (_vm.Cleanup.IsBusy && !_mayClose)
        {
            // Close once the current file is done and the log is written.
            e.Cancel = true;
            if (_vm.Cleanup.IsCleaning && !ConfirmWindow.AskStop(this)) { _restart = false; return; }
            await _vm.Cleanup.StopAndFinishAsync();
            _mayClose = true;
            Close();
            return;
        }
        _vm.About.Updater.InstallOnExit(_restart);
    }
}
