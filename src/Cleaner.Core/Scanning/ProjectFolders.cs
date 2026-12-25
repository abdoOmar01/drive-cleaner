using System.ComponentModel;
using Cleaner.Core.Native;
using Cleaner.Core.Safety;

namespace Cleaner.Core.Scanning;

/// <summary>
/// Finds folders inside code projects that build tools create again. A folder only counts if the files that
/// recreate it sit next to it. Finished output (such as bin, dist or build\outputs) is never included.
/// </summary>
public static class ProjectFolders
{
    private const int MaxDepth = 8;
    private static readonly TimeSpan ActiveFor = TimeSpan.FromDays(14);

    private static readonly string[] LockFiles = ["package-lock.json", "yarn.lock", "pnpm-lock.yaml", "bun.lock", "bun.lockb"];
    private static readonly string[] Gradle = ["build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts"];

    private static readonly (string Relative, Func<HashSet<string>, bool> Applies)[] Rules =
    [
        // Without a lock file, reinstalling could bring different versions.
        ("node_modules", names => names.Contains("package.json") && LockFiles.Any(names.Contains)),
        (@".angular\cache", names => names.Contains("angular.json")),
        (".gradle", names => Gradle.Any(names.Contains)),
        (".cxx", names => Gradle.Any(names.Contains)),
        (@"build\intermediates", names => Gradle.Any(names.Contains)),
        (@"build\tmp", names => Gradle.Any(names.Contains)),
        ("obj", names => names.Any(n => Path.GetExtension(n).ToLowerInvariant() is ".csproj" or ".fsproj" or ".vbproj")),
    ];

    /// <summary>Folders not worth searching, and ignored when judging whether a project is in use.</summary>
    private static readonly HashSet<string> Generated = new(StringComparer.OrdinalIgnoreCase)
        { "node_modules", "build", "obj", "bin", "dist", "AppData", "__pycache__", "site-packages" };

    /// <param name="Active">The project itself changed in the last two weeks.</param>
    public sealed record Found(string Path, bool Active);

    /// <summary>Checked again right before deleting.</summary>
    public static bool IsRebuildable(string folder)
    {
        foreach (var (relative, applies) in Rules)
        {
            if (!folder.EndsWith('\\' + relative, StringComparison.OrdinalIgnoreCase)) continue;
            string project = folder[..^(relative.Length + 1)];
            if (TryRead(project) is { } entries && applies(FileNames(entries))) return true;
        }
        return false;
    }

    public static List<Found> Find(IEnumerable<string> roots, PathGuard guard, CancellationToken cancel)
    {
        var found = new List<Found>();
        var pending = new Stack<(string Path, int Depth)>(roots.Select(r => (r, 0)));
        while (pending.TryPop(out var item))
        {
            cancel.ThrowIfCancellationRequested();
            if (TryRead(item.Path) is not { } entries) continue;

            var names = FileNames(entries);
            bool? active = null;
            foreach (var (relative, applies) in Rules)
            {
                if (!entries.Any(e => e.IsDirectory && !e.IsLink && e.Name.Equals(relative.Split('\\')[0], StringComparison.OrdinalIgnoreCase)) || !applies(names)) continue;
                string path = Path.Combine(item.Path, relative);
                if (Directory.Exists(path)) found.Add(new(path, active ??= ChangedSince(item.Path, DateTime.UtcNow - ActiveFor, cancel)));
            }

            if (item.Depth >= MaxDepth) continue;
            foreach (var entry in entries)
            {
                if (!entry.IsDirectory || entry.IsLink || entry.Name[0] is '.' or '$' || Generated.Contains(entry.Name)) continue;
                string child = Path.Combine(item.Path, entry.Name);
                if (!guard.IsSystemOrProgram(child)) pending.Push((child, item.Depth + 1));
            }
        }
        return found;
    }

    private static bool ChangedSince(string project, DateTime since, CancellationToken cancel)
    {
        var pending = new Stack<string>([project]);
        while (pending.TryPop(out var folder))
        {
            cancel.ThrowIfCancellationRequested();
            if (TryRead(folder) is not { } entries) return true; // cannot tell, so assume it is in use
            foreach (var entry in entries)
            {
                if (entry.IsLink) continue;
                if (!entry.IsDirectory) { if (entry.NewestUtc > since) return true; }
                else if (entry.Name[0] != '.' && !Generated.Contains(entry.Name)) pending.Push(Path.Combine(folder, entry.Name));
            }
        }
        return false;
    }

    private static HashSet<string> FileNames(List<DirEntry> entries) =>
        entries.Where(e => !e.IsDirectory).Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static List<DirEntry>? TryRead(string path)
    {
        try { return NativeDirectory.Read(path); }
        catch (Win32Exception) { return null; }
    }
}
