using System.ComponentModel;
using Cleaner.App.ViewModels;

namespace Cleaner.App.Views;

public partial class CleanupPage
{
    public CleanupPage()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is CleanupVm old) old.PropertyChanged -= OnChanged;
            if (e.NewValue is CleanupVm now) now.PropertyChanged += OnChanged;
        };
    }

    /// <summary>The results appear above the list, which may be scrolled down.</summary>
    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CleanupVm.Results) && sender is CleanupVm { Results: not null }) ListScroll.ScrollToTop();
    }
}
