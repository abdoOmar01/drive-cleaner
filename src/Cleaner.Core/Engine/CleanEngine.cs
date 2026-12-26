using System.Diagnostics;
using Cleaner.Core.Categories;
using Cleaner.Core.Safety;
using Cleaner.Core.Scanning;
using Cleaner.Core.Tools;

namespace Cleaner.Core.Engine;

/// <param name="Note">Shown to the user when something needs explaining, for example why it was skipped.</param>
public sealed record CategoryResult(string Id, long BytesFreed, long FilesDeleted, long Skipped, string? Note = null, bool Failed = false, bool Stopped = false);

/// <param name="Bytes">Null when the size cannot be known without administrator rights.</param>
public sealed record CategorySize(long? Bytes, long RecentBytes, IReadOnlyList<SizePart> Parts);

/// <param name="CanChoose">A single item the user can keep or remove, rather than a whole cache folder.</param>
/// <param name="ActiveProject">Belongs to a project that changed recently, so it starts unticked.</param>
/// <param name="LooksLikeWork">Looks like a project or document, so it stays unless the user says otherwise.</param>
public sealed record SizePart(string Path, long Bytes, bool CanChoose = false, bool LooksLikeWork = false, bool ActiveProject = false);

/// <param name="BytesFreed">Freed so far in this category.</param>
/// <param name="Percent">Set when the size is unknown but the tool reports how far it is.</param>
public sealed record CleanProgress(string Name, long BytesFreed, int? Percent = null);

public sealed class CleanEngine(PathGuard guard, ICleanLog log)
{
    private const int MaxItemsListed = 15;

    /// <summary>Works out what a category would free. Reads only.</summary>
    public static CategorySize Measure(Category category, CancellationToken cancel)
    {
        switch (category.Kind)
        {
            case CategoryKind.RecycleBin: return new(RecycleBin.Query(category.Drive).Bytes, 0, []);
            case CategoryKind.Projects: return MeasureProjects(SystemTools.GetFixedDrives(), PathGuard.Default, cancel);
            case CategoryKind.Hibernation: return new(SystemTools.HibernationOn ? SystemTools.HibernationFileSize : 0, 0, []);
            case CategoryKind.ComponentStore or CategoryKind.DeliveryOptimization: return new(null, 0, []);
        }

        var parts = new List<SizePart>();
        var total = default(Measurement);
        foreach (var target in category.Targets)
        {
            // Temp folders hold unrelated things, so name them. Caches are fine as one line.
            var items = target.Age == AgeRule.PerTopLevelItem ? new List<TopItem>() : null;
            var part = TreeMeasure.Measure(target, cancel, items);
            total += part;
            if (part.Bytes == 0) continue;
            if (items is null) { parts.Add(new(target.Display, part.Bytes)); continue; }

            // The admin helper is sent names only, so choices per item are not offered there and work is always kept.
            if (category.NeedsAdmin)
            {
                total = total with { Bytes = total.Bytes - items.Where(i => i.LooksLikeWork).Sum(i => i.Bytes) };
                items.RemoveAll(i => i.LooksLikeWork);
            }
            var ordered = items.OrderByDescending(i => i.LooksLikeWork).ThenByDescending(i => i.Bytes).ToList();
            int listed = Math.Max(MaxItemsListed, ordered.Count(i => i.LooksLikeWork));
            parts.AddRange(ordered.Take(listed).Select(i => new SizePart(i.Path, i.Bytes, !category.NeedsAdmin, i.LooksLikeWork)));
            if (ordered.Count > listed)
                parts.Add(new($"{ordered.Count - listed:N0} smaller items in {target.Root}", ordered.Skip(listed).Sum(i => i.Bytes)));
        }
        bool unknown = total.Unreadable && total.Bytes == 0;
        return new(unknown ? null : total.Bytes, total.RecentBytes, parts);
    }

    internal static CategorySize MeasureProjects(IEnumerable<string> roots, PathGuard guard, CancellationToken cancel)
    {
        const long worthListing = 1 << 20;
        var parts = ProjectFolders.Find(roots, guard, cancel)
            .AsParallel().WithDegreeOfParallelism(4).WithCancellation(cancel)
            .Select(f => new SizePart(f.Path, TreeMeasure.Measure(new(f.Path), cancel).Bytes, true, ActiveProject: f.Active))
            .Where(p => p.Bytes >= worthListing).ToList();
        return new(parts.Sum(p => p.Bytes), 0, parts.OrderByDescending(p => p.Bytes).ToList());
    }

    public static bool IsBlocked(Category category) => category.BlockedBy.Any(name =>
    {
        var found = Process.GetProcessesByName(name);
        foreach (var process in found) process.Dispose();
        return found.Length > 0;
    });

    /// <summary>Cleans one category. Problems become part of the result, so the rest can carry on.</summary>
    public CategoryResult Clean(Category category, Action<CleanProgress>? progress, CancellationToken cancel)
    {
        log.Write("START", category.Id, category.Name);
        progress?.Invoke(new(category.Name, 0));
        var sinceReport = Stopwatch.StartNew();
        SafeDeleter deleter = null!;
        deleter = new(guard, log, cancel)
        {
            Deleted = () =>
            {
                if (sinceReport.ElapsedMilliseconds < 100) return;
                sinceReport.Restart();
                progress?.Invoke(new(category.Name, deleter.Stats.BytesFreed));
            },
        };
        CategoryResult result;
        try
        {
            if (IsBlocked(category))
                return Finish(new(category.Id, 0, 0, 0, $"Skipped. Close {category.BlockedByName}, then try again."));

            long before = SystemTools.FreeSpace;
            switch (category.Kind)
            {
                case CategoryKind.RecycleBin:
                    var (bytes, items) = RecycleBin.Query(category.Drive);
                    RecycleBin.Empty(category.Drive);
                    result = new(category.Id, bytes, items, 0);
                    break;
                case CategoryKind.Hibernation:
                    long size = SystemTools.HibernationFileSize;
                    SystemTools.SetHibernation(false);
                    result = new(category.Id, size, 0, 0);
                    break;
                case CategoryKind.DeliveryOptimization:
                    SystemTools.CleanDeliveryOptimization(cancel);
                    result = new(category.Id, Math.Max(0, SystemTools.FreeSpace - before), 0, 0);
                    break;
                case CategoryKind.ComponentStore:
                    SystemTools.CleanComponentStore(p => progress?.Invoke(new(category.Name, 0, p)), cancel);
                    result = new(category.Id, Math.Max(0, SystemTools.FreeSpace - before), 0, 0);
                    break;
                default:
                    if (category.Id == "winupdate" && SystemTools.UpdateNeedsRestart)
                        return Finish(new(category.Id, 0, 0, 0, "Skipped. An update is waiting for a restart. Restart, then try again."));
                    void EmptyAll() { foreach (var target in category.Targets) deleter.Empty(target); }
                    if (category.PauseServices.Count > 0) SystemTools.WithServicesPaused(category.PauseServices, EmptyAll);
                    else EmptyAll();
                    result = FromStats(category, deleter.Stats);
                    break;
            }
        }
        catch (OperationCanceledException) { result = FromStats(category, deleter.Stats) with { Note = "Stopped early.", Stopped = true }; }
        catch (Exception e)
        {
            result = FromStats(category, deleter.Stats) with { Note = e.Message, Failed = true };
        }
        return Finish(result);

        CategoryResult Finish(CategoryResult r)
        {
            log.Write("RESULT", r.Id, $"freed={r.BytesFreed} files={r.FilesDeleted} skipped={r.Skipped} {r.Note}");
            return r;
        }
    }

    private static CategoryResult FromStats(Category category, DeleteStats stats) =>
        new(category.Id, stats.BytesFreed, stats.FilesDeleted, stats.Skipped,
            Explain(stats));

    private static string? Explain(DeleteStats stats)
    {
        var reasons = new List<string>();
        if (stats.InUse > 0) reasons.Add($"{stats.InUse:N0} in use");
        if (stats.Denied > 0) reasons.Add($"{stats.Denied:N0} protected");
        if (stats.Refused > 0) reasons.Add($"{stats.Refused:N0} linked to another place");
        return reasons.Count == 0 ? null : $"Left alone: {string.Join(", ", reasons)}.";
    }
}
