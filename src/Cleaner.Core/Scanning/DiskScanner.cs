using System.Collections.Concurrent;
using System.ComponentModel;
using Cleaner.Core.Native;
using Cleaner.Core.Safety;

namespace Cleaner.Core.Scanning;

public sealed class FolderNode(string name, FolderNode? parent)
{
    public string Name { get; } = name;
    public FolderNode? Parent { get; } = parent;
    public List<FolderNode> Folders { get; } = [];
    /// <summary>Everything inside, including subfolders, once the scan has finished.</summary>
    public long Size { get; internal set; }
    public long Files { get; internal set; }
    public bool Unreadable { get; internal set; }
    /// <summary>Number of folders inside that could not be read.</summary>
    public int UnreadableInside { get; internal set; }

    public string FullPath => Parent is null ? Name : Path.Combine(Parent.FullPath, Name);

    /// <summary>Updates totals up the tree after something was removed.</summary>
    public void Subtract(long size, long files)
    {
        for (var node = this; node is not null; node = node.Parent)
        {
            node.Size -= size;
            node.Files -= files;
        }
    }
}

public sealed record FileItem(string Path, long Size);

public sealed record ScanProgress(long Files, long Bytes);

public sealed record ScanResult(FolderNode Root, IReadOnlyList<FileItem> LargestFiles);

/// <summary>Sizes a whole folder tree in parallel. Links are not followed, so nothing is counted twice.</summary>
public static class DiskScanner
{
    public static Task<ScanResult> ScanAsync(string root, int largest, IProgress<ScanProgress>? progress, CancellationToken cancel) =>
        Task.Factory.StartNew(() => Scan(root, largest, progress, cancel), cancel, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>Files directly inside one folder, largest first. Used when a folder is opened in the tree.</summary>
    public static List<FileItem> FilesIn(string folder)
    {
        try
        {
            return NativeDirectory.Read(folder).Where(e => !e.IsDirectory && !e.IsLink)
                .Select(e => new FileItem(Path.Combine(folder, e.Name), e.Size)).OrderByDescending(f => f.Size).ToList();
        }
        catch (Win32Exception) { return []; }
    }

    private static ScanResult Scan(string rootPath, int largest, IProgress<ScanProgress>? progress, CancellationToken cancel)
    {
        var root = new FolderNode(rootPath, null);
        using var queue = new BlockingCollection<(FolderNode Node, string Path)>(new ConcurrentStack<(FolderNode, string)>());
        queue.Add((root, rootPath), cancel);
        int pending = 1;
        long files = 0, bytes = 0;

        // Windows stores one file under several names (hard links), mostly in WinSxS. Count each once.
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var seen = new ConcurrentDictionary<long, byte>();
        var tops = new ConcurrentBag<PriorityQueue<FileItem, long>>();

        void Work()
        {
            var top = new PriorityQueue<FileItem, long>();
            tops.Add(top);
            foreach (var (node, path) in queue.GetConsumingEnumerable(cancel))
            {
                try
                {
                    bool dedupe = PathGuard.IsSameOrInside(path, windows);
                    foreach (var entry in NativeDirectory.Read(path))
                    {
                        if (entry.IsLink) continue;
                        string child = Path.Combine(path, entry.Name);
                        if (entry.IsDirectory)
                        {
                            var folder = new FolderNode(entry.Name, node);
                            node.Folders.Add(folder);
                            Interlocked.Increment(ref pending);
                            queue.Add((folder, child), cancel);
                            continue;
                        }
                        node.Files++;
                        if (dedupe && !seen.TryAdd(entry.FileId, 0)) continue;
                        node.Size += entry.Size;
                        if (top.Count < largest) top.Enqueue(new(child, entry.Size), entry.Size);
                        else if (top.TryPeek(out _, out long least) && entry.Size > least)
                            top.EnqueueDequeue(new(child, entry.Size), entry.Size);
                    }
                    Interlocked.Add(ref files, node.Files);
                    Interlocked.Add(ref bytes, node.Size);
                }
                catch (Win32Exception) { node.Unreadable = true; }
                finally { if (Interlocked.Decrement(ref pending) == 0) queue.CompleteAdding(); }
            }
        }

        using (new Timer(_ => progress?.Report(new(Interlocked.Read(ref files), Interlocked.Read(ref bytes))), null, 200, 200))
        {
            var workers = Enumerable.Range(0, Math.Clamp(Environment.ProcessorCount, 2, 8))
                .Select(_ => Task.Factory.StartNew(Work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
            try { Task.WaitAll(workers); }
            catch (AggregateException) when (cancel.IsCancellationRequested) { throw new OperationCanceledException(cancel); }
        }

        Total(root);
        var biggest = tops.SelectMany(t => t.UnorderedItems).Select(i => i.Element)
            .OrderByDescending(f => f.Size).Take(largest).ToList();
        return new(root, biggest);
    }

    private static void Total(FolderNode node)
    {
        foreach (var child in node.Folders)
        {
            Total(child);
            node.Size += child.Size;
            node.Files += child.Files;
            node.UnreadableInside += child.UnreadableInside + (child.Unreadable ? 1 : 0);
        }
        node.Folders.Sort((a, b) => b.Size.CompareTo(a.Size));
        node.Folders.TrimExcess();
    }
}
