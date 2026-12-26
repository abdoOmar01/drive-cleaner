using System.Windows;
using Cleaner.App.ViewModels;
using Cleaner.Core.Categories;

namespace Cleaner.App.Views;

public partial class ConfirmWindow : Window
{
    private ConfirmWindow(Window owner, string heading, string detail, string action, IEnumerable<PartRow> items)
    {
        InitializeComponent();
        Owner = owner;
        Title = heading;
        Heading.Text = heading;
        Detail.Text = detail;
        Ok.Content = action;
        Items.ItemsSource = items;
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;

    public static bool AskClean(Window owner, IReadOnlyList<CategoryVm> items)
    {
        var detail = new List<string> { "This cannot be undone. Files in use are skipped." };
        if (items.Any(i => i.NeedsAdmin)) detail.Add("Windows will ask for administrator permission.");
        if (items.Any(i => i.Category.Kind == CategoryKind.Hibernation)) detail.Add("Hibernate and Fast Startup will be turned off.");
        if (items.Any(i => i.Category.Kind == CategoryKind.RecycleBin)) detail.Add("Items in the Recycle Bin can no longer be restored.");
        return new ConfirmWindow(owner, "Permanently delete these?", string.Join(" ", detail), "Delete",
            items.Select(i => new PartRow(i.Name, i.SizeText))).ShowDialog() == true;
    }

    public static bool AskStop(Window owner) =>
        new ConfirmWindow(owner, "Stop cleaning and close?", "What has been deleted stays deleted, and the rest is left as it is.", "Stop and close", []).ShowDialog() == true;

    public static bool AskRecycle(Window owner, RowVm row, string? warning) =>
        new ConfirmWindow(owner, $"Move {row.Name} to the Recycle Bin?",
            string.Join(" ", new[] { warning, "You can restore it from the bin. The space is freed once the bin is emptied." }.Where(s => s is not null)),
            "Move to bin", [new PartRow(row.Path, row.SizeText)]).ShowDialog() == true;
}
