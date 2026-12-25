using System.ComponentModel;
using Cleaner.Core.Native;

namespace Cleaner.Core.Safety;

/// <summary>Spots project folders that ended up in a temp folder, so they are not removed as junk.</summary>
internal static class WorkDetector
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".hg", ".svn", ".gitignore", "package.json", "pyproject.toml", "requirements.txt", "Cargo.toml", "go.mod", "pom.xml",
        "build.gradle", "build.gradle.kts", "settings.gradle", "CMakeLists.txt", "Makefile", "project.godot", "pubspec.yaml", "composer.json",
    };
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".sln", ".slnx", ".csproj", ".vcxproj", ".fsproj", ".docx", ".xlsx", ".pptx", ".psd", ".blend", ".kdbx", ".apk", ".aab",
    };

    /// <summary>Looks at the item and the first two levels inside it. If it cannot be read, assume it matters.</summary>
    public static bool LooksLikeWork(string path, DirEntry entry) =>
        entry.IsDirectory ? !entry.IsLink && Folder(path, 2) : Extensions.Contains(Path.GetExtension(entry.Name));

    private static bool Folder(string path, int levels)
    {
        List<DirEntry> children;
        try { children = NativeDirectory.Read(path); }
        catch (Win32Exception) { return true; }
        return children.Any(c => Names.Contains(c.Name) || (!c.IsDirectory && Extensions.Contains(Path.GetExtension(c.Name)))) ||
               (levels > 1 && children.Any(c => c.IsDirectory && !c.IsLink && Folder(Path.Combine(path, c.Name), levels - 1)));
    }
}
