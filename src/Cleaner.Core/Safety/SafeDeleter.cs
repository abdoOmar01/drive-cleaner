using System.ComponentModel;
using System.IO.Enumeration;
using Cleaner.Core.Categories;
using Cleaner.Core.Engine;
using Cleaner.Core.Native;
using Cleaner.Core.Scanning;
using Microsoft.Win32.SafeHandles;

namespace Cleaner.Core.Safety;

public sealed class DeleteStats
{
    public long BytesFreed, FilesDeleted, InUse, Denied, TooRecent, Refused;
    public long Skipped => InUse + Denied + Refused;
}

/// <summary>
/// Permanently empties category folders. Each item is opened without following links, checked against the
/// path we meant to delete, and deleted through that same handle. Folders are held open while their contents
/// are processed, so nobody can swap one for a link to somewhere else in between.
/// </summary>
public sealed class SafeDeleter(PathGuard guard, ICleanLog log, CancellationToken cancel)
{
    private const uint OpenFlags = Win32.FLAG_BACKUP_SEMANTICS | Win32.FLAG_OPEN_REPARSE_POINT;
    private DateTime _cutoff;

    public DeleteStats Stats { get; } = new();

    /// <summary>Called after each deleted file.</summary>
    internal Action? Deleted { get; init; }

    /// <summary>Test hook, called just before an item is opened for deletion.</summary>
    internal Action<string>? BeforeOpen { get; init; }

    public void Empty(CleanTarget target)
    {
        string root = PathGuard.Normalize(target.Root);
        if (!guard.IsCleanRootAllowed(target))
        {
            Stats.Refused++;
            log.Write("REFUSED", root, "protected folder");
            return;
        }

        SafeFileHandle handle;
        try { handle = Win32.Open(root, Win32.FILE_LIST_DIRECTORY | Win32.FILE_READ_ATTRIBUTES | Win32.SYNCHRONIZE, Win32.SHARE_READ_WRITE, OpenFlags); }
        catch (Win32Exception e) { Report(root, e); return; }

        using (handle)
        {
            // Also catches a parent folder that was redirected, for example to another drive.
            if (!IsExpected(handle, root) || Win32.IsLink(handle))
            {
                Stats.Refused++;
                log.Write("REFUSED", root, "folder is a link to another place");
                return;
            }

            _cutoff = DateTime.UtcNow - target.MinAge;
            foreach (var entry in Read(root, handle))
            {
                cancel.ThrowIfCancellationRequested();
                if (target.FilePattern is { } pattern &&
                    (entry.IsDirectory || !FileSystemName.MatchesSimpleExpression(pattern, entry.Name))) continue;

                string path = Path.Combine(root, entry.Name);
                if (target.Age == AgeRule.PerTopLevelItem && !TreeMeasure.IsOlderThan(path, entry, _cutoff, cancel))
                {
                    Stats.TooRecent++;
                    log.Write("KEPT", path, "used recently");
                    continue;
                }
                if (target.Keep.Contains(path) || (target.Age == AgeRule.PerTopLevelItem &&
                    !target.RemoveAnyway.Contains(path) && WorkDetector.LooksLikeWork(path, entry)))
                {
                    log.Write("KEPT", path, target.Keep.Contains(path) ? "you chose to keep it" : "looks like a project or document");
                    continue;
                }
                Delete(path, entry, target.Age == AgeRule.PerFile);
            }
        }
    }

    /// <returns>True if the item is gone.</returns>
    private bool Delete(string path, DirEntry entry, bool checkAge)
    {
        cancel.ThrowIfCancellationRequested();
        BeforeOpen?.Invoke(path);
        return entry.IsDirectory && !entry.IsLink ? DeleteFolder(path, checkAge) : DeleteFile(path, entry, checkAge);
    }

    private bool DeleteFolder(string path, bool checkAge)
    {
        try
        {
            using var handle = Win32.Open(path,
                Win32.FILE_LIST_DIRECTORY | Win32.FILE_READ_ATTRIBUTES | Win32.DELETE | Win32.SYNCHRONIZE,
                Win32.SHARE_READ_WRITE, OpenFlags);
            if (!IsExpected(handle, path) || Win32.IsLink(handle)) return Refuse(path);

            bool empty = true;
            foreach (var child in Read(path, handle))
                empty &= Delete(Path.Combine(path, child.Name), child, checkAge);
            if (!empty) return false;
            Win32.DeleteByHandle(handle);
            return true;
        }
        catch (Win32Exception e) { return Report(path, e); }
    }

    private bool DeleteFile(string path, DirEntry entry, bool checkAge)
    {
        if (checkAge && entry.NewestUtc > _cutoff) { Stats.TooRecent++; return false; }
        try
        {
            // Sharing nothing means this fails if any program has the file open.
            using var handle = Win32.Open(path, Win32.DELETE | Win32.FILE_READ_ATTRIBUTES, Win32.SHARE_NONE, OpenFlags);
            if (!IsExpected(handle, path)) return Refuse(path);
            var info = Win32.Standard(handle);
            Win32.DeleteByHandle(handle);

            // A file with other hard links still takes up its space.
            long freed = info.NumberOfLinks > 1 || entry.IsLink ? 0 : info.AllocationSize;
            Stats.FilesDeleted++;
            Stats.BytesFreed += freed;
            log.Write("DELETED", path, freed.ToString());
            Deleted?.Invoke();
            return true;
        }
        catch (Win32Exception e) { return Report(path, e); }
    }

    private List<DirEntry> Read(string path, SafeFileHandle handle)
    {
        try { return NativeDirectory.Read(handle); }
        catch (Win32Exception e) { Report(path, e); return []; }
    }

    private static bool IsExpected(SafeFileHandle handle, string path) =>
        Win32.FinalPath(handle).Equals(path, StringComparison.OrdinalIgnoreCase);

    private bool Refuse(string path)
    {
        Stats.Refused++;
        log.Write("REFUSED", path, "changed while cleaning");
        return false;
    }

    private bool Report(string path, Win32Exception e)
    {
        switch (e.NativeErrorCode)
        {
            case Win32.ERROR_FILE_NOT_FOUND or Win32.ERROR_PATH_NOT_FOUND:
                return true;
            case Win32.ERROR_SHARING_VIOLATION or Win32.ERROR_LOCK_VIOLATION or Win32.ERROR_USER_MAPPED_FILE:
                Stats.InUse++;
                log.Write("SKIPPED", path, "in use");
                return false;
            default:
                Stats.Denied++;
                log.Write("SKIPPED", path, e.Message);
                return false;
        }
    }
}
