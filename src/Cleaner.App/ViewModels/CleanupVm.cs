using System.Collections.ObjectModel;
using System.Diagnostics;
using Cleaner.App.Elevation;
using Cleaner.App.Services;
using Cleaner.Core.Categories;
using Cleaner.Core.Engine;
using Cleaner.Core.Safety;
using Cleaner.Core.Tools;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cleaner.App.ViewModels;

public sealed record GroupVm(string Title, string Hint, ObservableCollection<CategoryVm> Items);

public sealed partial class CleanupVm : ObservableObject
{
    private readonly DrivesVm _drives;
    private readonly Settings _settings;
    private readonly GroupVm _bins;
    private CancellationTokenSource? _stop;
    private string? _lastLog;

    public CleanupVm(DrivesVm drives, Settings settings)
    {
        _drives = drives;
        _settings = settings;
        _bins = Group(CategoryGroup.RecycleBin, "Recycle Bin", "Holds what you removed in Space explorer");
        Groups = new[]
        {
            Group(CategoryGroup.Junk, "Junk", "Safe to remove"),
            Group(CategoryGroup.Browsers, "Browsers", "Pages load a little slower the first time"),
            Group(CategoryGroup.Developer, "Developer caches", "Downloaded again when a project needs them"),
            Group(CategoryGroup.System, "Windows", "Asks for administrator permission"),
            Group(CategoryGroup.SystemTools, "Bigger changes", "Read the description before choosing these"),
            _bins,
        }.Where(g => g.Items.Count > 0).ToList();
    }

    public IReadOnlyList<GroupVm> Groups { get; }
    private IEnumerable<CategoryVm> All => Groups.SelectMany(g => g.Items);

    /// <summary>Asks the user to confirm. Set by the view.</summary>
    public Func<IReadOnlyList<CategoryVm>, bool> Confirm { get; set; } = _ => false;

    [ObservableProperty] public partial string Status { get; set; } = "";
    [ObservableProperty] public partial string SelectionText { get; set; } = "";
    [ObservableProperty] public partial bool HibernationOff { get; set; }
    [ObservableProperty] public partial bool HasOldWindows { get; set; }
    [ObservableProperty] public partial ResultsVm? Results { get; set; }

    /// <summary>0 to 1, or unknown while <see cref="ProgressUnknown"/>.</summary>
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial bool ProgressUnknown { get; set; }

    /// <summary>Files are being deleted, as opposed to only being read.</summary>
    [ObservableProperty] public partial bool IsCleaning { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(CleanCommand), nameof(StopCommand), nameof(HibernationOnCommand), nameof(RecheckCommand))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; set; }
    public bool IsIdle => !IsBusy;

    private bool CanClean => !IsBusy && All.Any(c => c.WillClean);

    private GroupVm Group(CategoryGroup group, string title, string hint) =>
        new(title, hint, new(CategoryCatalog.All.Where(c => c.Group == group && c.Available).Select(NewItem)));

    private CategoryVm NewItem(Category category)
    {
        var item = new CategoryVm(category, _settings);
        item.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CategoryVm.WillClean)) UpdateSelection(); };
        return item;
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task Scan() => Work(async cancel =>
    {
        Results = null;
        await Task.Run(PathGuard.Refresh, cancel);
        await Measure(All.ToList(), cancel);
        Status = "Nothing has been deleted. Review the list, then choose Clean.";
    });

    [RelayCommand(CanExecute = nameof(CanClean))]
    private async Task Clean()
    {
        var chosen = All.Where(c => c.WillClean).ToList();
        if (!Confirm(chosen)) return;

        await Work(async cancel =>
        {
            IsCleaning = true;
            Results = null;
            Progress = 0;
            long before = SystemTools.TotalFreeSpace;
            var results = new List<CategoryResult>();
            var problems = new List<string>();

            // The bar follows bytes, as sizes differ far more than the number of categories.
            double expected = Math.Max(1, chosen.Sum(c => c.Bytes ?? 0));
            long done = 0;
            IProgress<CleanProgress> progress = new Progress<CleanProgress>(p =>
            {
                if (!IsCleaning || cancel.IsCancellationRequested) return; // a late report
                bool unknown = chosen.FirstOrDefault(c => c.Name == p.Name)?.Bytes is null;
                ProgressUnknown = unknown && p.Percent is null;
                Progress = p.Percent is { } percent ? percent / 100.0 : Math.Min(1, (done + p.BytesFreed) / expected);
                long freed = results.Sum(r => r.BytesFreed) + p.BytesFreed;
                Status = $"Cleaning: {p.Name}" + (p.Percent is not null ? $", {p.Percent}%" : freed > 0 ? $". Freed {Format.Size(freed)} so far." : "…");
            });
            void Add(CategoryResult result)
            {
                results.Add(result);
                done += chosen.First(c => c.Category.Id == result.Id).Bytes ?? 0;
            }

            using (var log = new FileCleanLog())
            {
                _lastLog = log.Path;

                // Administrator work first, so its prompt appears while the user is still here.
                var admin = chosen.Where(c => c.NeedsAdmin).Select(c => c.Category.Id).ToList();
                if (admin.Count > 0)
                {
                    Status = "Waiting for administrator permission…";
                    ProgressUnknown = true;
                    var outcome = await ElevatedRunner.RunAsync(admin, log, progress, cancel);
                    if (outcome.Declined) problems.Add("Windows items were not cleaned because administrator permission was declined.");
                    if (outcome.Problem is not null) problems.Add(outcome.Problem);
                    outcome.Results.ForEach(Add);
                }

                var engine = new CleanEngine(PathGuard.Default, log);
                foreach (var item in chosen.Where(c => !c.NeedsAdmin))
                {
                    if (cancel.IsCancellationRequested) break;
                    var category = item.WithChoices();
                    Add(await Task.Run(() => engine.Clean(category, progress.Report, cancel), CancellationToken.None));
                }
            }

            long total = Math.Max(0, SystemTools.TotalFreeSpace - before);
            IsCleaning = false;
            bool stopped = cancel.IsCancellationRequested;
            Results = new((stopped ? "Stopped. " : "") + $"Freed {Format.Size(total)}",
                results.Select(r => ResultRow.From(chosen.First(c => c.Category.Id == r.Id).Name, r)).ToList(),
                problems.Count > 0 ? string.Join(" ", problems) : null);
            if (!_closing) await Measure(chosen, CancellationToken.None);
            Status = stopped ? "Stopped before finishing." : "Finished.";
        });
    }

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Stop()
    {
        Status = IsCleaning ? "Stopping… Windows may need to finish a step first." : "Stopping…";
        ProgressUnknown = true;
        _stop?.Cancel();
    }

    private bool _closing;
    private TaskCompletionSource? _finished;

    /// <summary>Stops as soon as it is safe, with the log complete.</summary>
    public Task StopAndFinishAsync()
    {
        _closing = true;
        if (!IsBusy) return Task.CompletedTask;
        _finished ??= new();
        if (_stop?.IsCancellationRequested == false) Stop();
        return _finished.Task;
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task HibernationOn() => Work(async cancel =>
    {
        Status = "Waiting for administrator permission…";
        ElevatedOutcome outcome;
        using (var log = new FileCleanLog())
            outcome = await ElevatedRunner.RunAsync([ElevatedRunner.HibernationOn], log, null, cancel);
        await Measure(All.Where(c => c.Category.Kind == CategoryKind.Hibernation).ToList(), cancel);
        Status = outcome.Declined ? "Hibernation is still off because permission was declined."
            : outcome.Problem ?? "Hibernation and Fast Startup are available again.";
    });

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void Recheck() => CheckBlocked();

    /// <summary>Notices programs opened or closed since the scan.</summary>
    public void CheckBlocked()
    {
        if (IsBusy) return;
        foreach (var item in All) item.CheckBlocked();
    }

    /// <summary>Adds or removes Recycle Bins as drives come and go.</summary>
    public async Task UpdateDrivesAsync()
    {
        var now = CategoryCatalog.RecycleBins().ToList();
        foreach (var gone in _bins.Items.Where(i => now.All(c => c.Id != i.Category.Id)).ToList()) _bins.Items.Remove(gone);
        var added = now.Where(c => _bins.Items.All(i => i.Category.Id != c.Id)).Select(NewItem).ToList();
        foreach (var item in added)
        {
            _bins.Items.Add(item);
            item.Show(await Task.Run(() => CleanEngine.Measure(item.Category, default)));
        }
        UpdateSelection();
    }

    [RelayCommand]
    private void OpenLog()
    {
        if (_lastLog is not null) Process.Start(new ProcessStartInfo(_lastLog) { UseShellExecute = true })?.Dispose();
    }

    [RelayCommand]
    private void CloseResults() => Results = null;

    [RelayCommand]
    private void OpenStorageSettings() =>
        Process.Start(new ProcessStartInfo("ms-settings:storagesense") { UseShellExecute = true })?.Dispose();

    private async Task Measure(IReadOnlyList<CategoryVm> items, CancellationToken cancel)
    {
        Status = "Scanning…";
        ProgressUnknown = true;
        foreach (var item in items) { item.SizeText = "Scanning…"; item.Note = null; }
        await Parallel.ForEachAsync(items, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancel }, async (item, token) =>
        {
            var size = CleanEngine.Measure(item.Category, token);
            await System.Windows.Application.Current.Dispatcher.InvokeAsync(() => { item.Show(size); item.CheckBlocked(); });
        });
        HibernationOff = !SystemTools.HibernationOn;
        HasOldWindows = SystemTools.HasOldWindows;
    }

    private async Task Work(Func<CancellationToken, Task> action)
    {
        using var stop = _stop = new CancellationTokenSource();
        IsBusy = true;
        try { await action(stop.Token); }
        catch (OperationCanceledException)
        {
            foreach (var item in All.Where(c => c.SizeText == "Scanning…")) item.SizeText = "Not scanned";
            Status = "Stopped.";
        }
        catch (Exception e) { Status = "Something went wrong: " + e.Message; }
        finally
        {
            _stop = null;
            IsCleaning = false;
            IsBusy = false;
            _drives.Refresh();
            UpdateSelection();
            _finished?.TrySetResult();
        }
    }

    private void UpdateSelection()
    {
        var chosen = All.Where(c => c.WillClean).ToList();
        long total = chosen.Sum(c => c.Bytes ?? 0);
        SelectionText = chosen.Count == 0 ? "Nothing selected"
            : total == 0 ? "Size unknown until cleaned"
            : (chosen.Any(c => c.Bytes is null) ? "At least " : "Up to ") + Format.Size(total) + " selected";
        CleanCommand.NotifyCanExecuteChanged();
    }
}
