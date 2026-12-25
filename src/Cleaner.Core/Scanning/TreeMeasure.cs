using System.ComponentModel;
using System.IO.Enumeration;
using Cleaner.Core.Categories;
using Cleaner.Core.Native;
using Cleaner.Core.Safety;

namespace Cleaner.Core.Scanning;

public readonly record struct Measurement(long Bytes, long Files, long RecentBytes, bool Unreadable)
{
    public static Measurement operator +(Measurement a, Measurement b) =>
        new(a.Bytes + b.Bytes, a.Files + b.Files, a.RecentBytes + b.RecentBytes, a.Unreadable || b.Unreadable);
}

internal readonly record struct TopItem(string Path, long Bytes, bool LooksLikeWork);

/// <summary>Sizes category folders with the same age rules the deleter uses. Never changes anything.</summary>
internal static class TreeMeasure
{
    /// <param name="items">If given, receives the size of each top-level item that would go.</param>
    public static Measurement Measure(CleanTarget target, CancellationToken cancel, List<TopItem>? items = null)
    {
        List<DirEntry> entries;
        try { entries = NativeDirectory.Read(target.Root); }
        catch (Win32Exception e)
        {
            bool missing = e.NativeErrorCode is Win32.ERROR_FILE_NOT_FOUND or Win32.ERROR_PATH_NOT_FOUND;
            return new(0, 0, 0, !missing);
        }

        var cutoff = DateTime.UtcNow - target.MinAge;
        var total = default(Measurement);
        var gate = new Lock();
        Parallel.ForEach(entries, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = 4 }, entry =>
        {
            if (target.FilePattern is { } pattern &&
                (entry.IsDirectory || !FileSystemName.MatchesSimpleExpression(pattern, entry.Name))) return;

            var walk = Walk(Path.Combine(target.Root, entry.Name), entry,
                target.Age == AgeRule.PerFile ? cutoff : DateTime.MaxValue, cancel);
            var part = target.Age == AgeRule.PerTopLevelItem && walk.Newest > cutoff
                ? new Measurement(0, 0, walk.Bytes, walk.Unreadable)
                : new Measurement(walk.Bytes, walk.Files, walk.RecentBytes, walk.Unreadable);
            string itemPath = Path.Combine(target.Root, entry.Name);
            bool work = items is not null && part.Files > 0 && WorkDetector.LooksLikeWork(itemPath, entry);
            lock (gate)
            {
                total += part;
                if (items is not null && part.Files > 0) items.Add(new(itemPath, part.Bytes, work));
            }
        });
        return total;
    }

    /// <summary>True if nothing in the item is newer than the cutoff. Unreadable content counts as new.</summary>
    public static bool IsOlderThan(string path, DirEntry entry, DateTime cutoff, CancellationToken cancel)
    {
        var walk = Walk(path, entry, DateTime.MaxValue, cancel);
        return !walk.Unreadable && walk.Newest <= cutoff;
    }

    private record struct WalkResult(long Bytes, long Files, long RecentBytes, DateTime Newest, bool Unreadable);

    private static WalkResult Walk(string path, DirEntry entry, DateTime fileCutoff, CancellationToken cancel)
    {
        var result = new WalkResult { Newest = entry.NewestUtc };
        var pending = new Stack<string>();
        Add(path, entry);
        while (pending.TryPop(out var folder))
        {
            cancel.ThrowIfCancellationRequested();
            try { foreach (var child in NativeDirectory.Read(folder)) Add(Path.Combine(folder, child.Name), child); }
            catch (Win32Exception) { result.Unreadable = true; }
        }
        return result;

        void Add(string itemPath, DirEntry item)
        {
            if (item.NewestUtc > result.Newest) result.Newest = item.NewestUtc;
            if (item.IsLink) return;
            if (item.IsDirectory) pending.Push(itemPath);
            else if (item.NewestUtc > fileCutoff) result.RecentBytes += item.Size;
            else { result.Bytes += item.Size; result.Files++; }
        }
    }
}
