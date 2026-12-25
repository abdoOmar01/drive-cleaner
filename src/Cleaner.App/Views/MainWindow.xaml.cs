using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using Cleaner.App.ViewModels;

namespace Cleaner.App.Views;

public sealed class MainVm
{
    public DrivesVm Drives { get; } = new();
    public CleanupVm Cleanup { get; }
    public ExplorerVm Explorer { get; }
    public MainVm() { Cleanup = new(Drives); Explorer = new(Drives); }
}

public partial class MainWindow : Window
{
    private readonly MainVm _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        _vm.Cleanup.Confirm = items => ConfirmWindow.AskClean(this, items);
        _vm.Explorer.Confirm = (row, warning) => ConfirmWindow.AskRecycle(this, row, warning);
        _vm.Explorer.Owner = () => new WindowInteropHelper(this).Handle;
        Loaded += (_, _) => _vm.Cleanup.ScanCommand.Execute(null); // reads only
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Stops cleanly between files. The administrator helper stops too when this app goes away.
        if (_vm.Cleanup.StopCommand.CanExecute(null)) _vm.Cleanup.StopCommand.Execute(null);
        if (_vm.Explorer.StopCommand.CanExecute(null)) _vm.Explorer.StopCommand.Execute(null);
        base.OnClosing(e);
    }
}
