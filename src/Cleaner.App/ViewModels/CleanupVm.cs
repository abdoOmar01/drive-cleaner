using System.Diagnostics;
using System.IO;
using Cleaner.App.Elevation;
using Cleaner.Core.Categories;
using Cleaner.Core.Engine;
using Cleaner.Core.Safety;
using Cleaner.Core.Tools;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cleaner.App.ViewModels;

public sealed partial class CleanupVm : ObservableObject
{
    private readonly DrivesVm _drives;
    private readonly List<CategoryVm> _all;
    private CancellationTokenSource? _stop;
    private string? _lastLog;

    public CleanupVm(DrivesVm drives)
    {
        _drives = drives;
        _all = CategoryCatalog.All.Select(c => new CategoryVm(c)).ToList();
        foreach (var item in _all) item.PropertyChanged += (_, _) => UpdateSelection();
        Groups =
        [
            Group(CategoryGroup.Junk, "Junk", "Safe to remove"),
            Group(CategoryGroup.Browsers, "Browsers", "Pages load a little slower the first time"),
            Group(CategoryGroup.Developer, "Developer caches", "Downloaded again when a project needs them"),
            Group(CategoryGroup.System, "Windows", "Asks for administrator permission"),
            Group(CategoryGroup.SystemTools, "Bigger changes", "Read the description before choosing these"),
            Group(CategoryGroup.RecycleBin, "Recycle Bin", "Holds what you removed in Space explorer"),
        ];
    }

    public IReadOnlyList<GroupVm> Groups { get; }

    /// <summary>Asks the user to confirm. Set by the view.</summary>
    public Func<IReadOnlyList<CategoryVm>, bool> Confirm { get; set; } = _ => false;

    [ObservableProperty] public partial string Status { get; set; } = "";
    [ObservableProperty] public partial string SelectionText { get; set; } = "";
    [ObservableProperty] public partial bool HasLog { get; set; }
    [ObservableProperty] public partial bool HibernationOff { get; set; }
    [ObservableProperty] public partial bool HasOldWindows { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(CleanCommand), nameof(StopCommand), nameof(HibernationOnCommand))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; set; }
    public bool IsIdle => !IsBusy;

    private bool CanClean => !IsBusy && _all.Any(c => c.WillClean);

    private GroupVm Group(CategoryGroup group, string title, string hint) =>
        new(title, hint, _all.Where(c => c.Category.Group == group).ToList());

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task Scan() => Work(async cancel =>
    {
        await Measure(_all, cancel);
        Status = "Nothing has been deleted. Review the list, then choose Clean.";
    });

    [RelayCommand(CanExecute = nameof(CanClean))]
    private async Task Clean()
    {
        var chosen = _all.Where(c => c.WillClean).ToList();
        if (!Confirm(chosen)) return;

        await Work(async cancel =>
        {
            long before = SystemTools.TotalFreeSpace;
            var results = new List<CategoryResult>();
            bool declined = false;
            string? problem = null;
            using (var log = new FileCleanLog())
            {
                _lastLog = log.Path;
                HasLog = true;

                // Administrator work first, so its prompt appears while the user is still here.
                var admin = chosen.Where(c => c.NeedsAdmin).Select(c => c.Category.Id).ToList();
                if (admin.Count > 0)
                {
                    Status = "Waiting for administrator permission…";
                    try
                    {
                        var done = await ElevatedRunner.RunAsync(admin, log, text => Status = "Cleaning " + text, cancel);
                        declined = done is null;
                        results.AddRange(done ?? []);
                    }
                    catch (Exception e) when (e is IOException or InvalidOperationException) { problem = e.Message; }
                }

                var engine = new CleanEngine(PathGuard.Default, log);
                foreach (var item in chosen.Where(c => !c.NeedsAdmin))
                {
                    if (cancel.IsCancellationRequested) break;
                    Status = $"Cleaning {item.Name}…";
                    var category = item.WithChoices();
                    results.Add(await Task.Run(() => engine.Clean(category, null, cancel), CancellationToken.None));
                }
            }

            long freed = Math.Max(0, SystemTools.TotalFreeSpace - before);
            Status = "Checking what is left…";
            await Measure(chosen, CancellationToken.None);
            foreach (var result in results.Where(r => r.Note is not null))
                _all.First(c => c.Category.Id == result.Id).Note = result.Note;

            long skipped = results.Sum(r => r.Skipped);
            Status = string.Join(" ", new[]
            {
                cancel.IsCancellationRequested ? "Stopped." : null,
                $"Freed {Format.Size(freed)}.",
                skipped > 0 ? $"Skipped {Format.Count(skipped, "item that was", "items that were")} in use or protected." : null,
                declined ? "Windows items were not cleaned because permission was declined." : null,
                problem,
            }.Where(s => s is not null));
        });
    }

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Stop()
    {
        Status = "Stopping…";
        _stop?.Cancel();
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task HibernationOn() => Work(async cancel =>
    {
        Status = "Waiting for administrator permission…";
        using (var log = new FileCleanLog())
        {
            var done = await ElevatedRunner.RunAsync([ElevatedRunner.HibernationOn], log, _ => { }, cancel);
            Status = done is null ? "Hibernation is still off because permission was declined." : "Hibernation and Fast Startup are available again.";
        }
        string message = Status;
        await Measure(_all.Where(c => c.Category.Kind == CategoryKind.Hibernation).ToList(), cancel);
        Status = message;
    });

    [RelayCommand]
    private void OpenLog()
    {
        if (_lastLog is not null) Process.Start(new ProcessStartInfo(_lastLog) { UseShellExecute = true })?.Dispose();
    }

    [RelayCommand]
    private void OpenStorageSettings() =>
        Process.Start(new ProcessStartInfo("ms-settings:storagesense") { UseShellExecute = true })?.Dispose();

    private async Task Measure(IReadOnlyList<CategoryVm> items, CancellationToken cancel)
    {
        Status = "Scanning…";
        foreach (var item in items) { item.SizeText = "Scanning…"; item.Note = null; }
        await Parallel.ForEachAsync(items, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancel }, async (item, token) =>
        {
            var size = CleanEngine.Measure(item.Category, token);
            bool blocked = size.Bytes is > 0 && CleanEngine.IsBlocked(item.Category);
            await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
            {
                item.Show(size);
                if (blocked) item.Note = $"Close {item.Category.BlockedByName} before cleaning this.";
            });
        });
        HibernationOff = !SystemTools.HibernationOn;
        HasOldWindows = SystemTools.HasOldWindows;
        _drives.Refresh();
    }

    private async Task Work(Func<CancellationToken, Task> action)
    {
        using var stop = _stop = new CancellationTokenSource();
        IsBusy = true;
        try { await action(stop.Token); }
        catch (OperationCanceledException)
        {
            foreach (var item in _all.Where(c => c.SizeText == "Scanning…")) item.SizeText = "Not scanned";
            Status = "Stopped.";
        }
        catch (Exception e) { Status = "Something went wrong: " + e.Message; }
        finally
        {
            _stop = null;
            IsBusy = false;
            _drives.Refresh();
            UpdateSelection();
        }
    }

    private void UpdateSelection()
    {
        var chosen = _all.Where(c => c.WillClean).ToList();
        long total = chosen.Sum(c => c.Bytes ?? 0);
        SelectionText = chosen.Count == 0 ? "Nothing selected"
            : (chosen.Any(c => c.Bytes is null) ? "At least " : "Up to ") + Format.Size(total) + " selected";
        CleanCommand.NotifyCanExecuteChanged();
    }
}
