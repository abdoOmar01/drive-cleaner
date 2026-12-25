using System.Windows;
using System.Windows.Input;
using Cleaner.App.ViewModels;

namespace Cleaner.App.Views;

public partial class ExplorerPage
{
    public ExplorerPage() => InitializeComponent();

    private ExplorerVm Vm => (ExplorerVm)DataContext;

    private void OnChevron(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is RowVm row) Vm.Toggle(row);
    }

    private void OnTreeDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is RowVm row) Vm.Toggle(row);
    }

    private void OnTreeKey(object sender, KeyEventArgs e)
    {
        if (Tree.SelectedItem is RowVm row && e.Key switch { Key.Right => !row.IsExpanded, Key.Left => row.IsExpanded, Key.Enter => true, _ => false })
        {
            Vm.Toggle(row);
            e.Handled = true;
        }
        else OnFileKey(sender, e);
    }

    private void OnFileKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete || !Vm.RecycleCommand.CanExecute(null)) return;
        Vm.RecycleCommand.Execute(null);
        e.Handled = true;
    }
}
