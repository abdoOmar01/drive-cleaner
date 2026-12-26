using static System.Environment;
using Cleaner.Core.Categories;
using Cleaner.Core.Scanning;
using Cleaner.Core.Tools;

namespace Cleaner.Core.Safety;

public enum Verdict { Allowed, Warn, Blocked, InstalledProgram }

public sealed record GuardResult(Verdict Verdict, string Reason = "")
{
    public static readonly GuardResult Ok = new(Verdict.Allowed);
}

/// <summary>Decides what may be deleted. Used before every deletion, whatever the UI already checked.</summary>
public sealed class PathGuard
{
    /// <summary>These and everything inside them are off limits in the explorer.</summary>
    private readonly string[] _systemTrees;
    /// <summary>These folders must stay, but things inside them may go.</summary>
    private readonly string[] _keepFolders;
    private readonly string[] _systemFiles;
    private readonly string[] _programs;
    private readonly string[] _drives;
    private readonly string _drive, _users, _profile;

    private static volatile PathGuard? _default;
    public static PathGuard Default => _default ??= Create();

    /// <summary>Picks up drives and programs added or removed since the last scan.</summary>
    public static void Refresh() => _default = Create();

    private static PathGuard Create() => new(InstalledPrograms.Locations(), SystemTools.GetFixedDrives());

    internal PathGuard(IEnumerable<string> installedPrograms, IEnumerable<string>? drives = null)
    {
        _drive = Path.GetPathRoot(SystemDirectory)!;
        _drives = (drives ?? []).Append(_drive).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        _profile = Normalize(GetFolderPath(SpecialFolder.UserProfile));
        _users = Path.GetDirectoryName(_profile)!;
        string local = GetFolderPath(SpecialFolder.LocalApplicationData);
        string roaming = GetFolderPath(SpecialFolder.ApplicationData);

        _systemTrees = new[]
        {
            GetFolderPath(SpecialFolder.Windows), GetFolderPath(SpecialFolder.ProgramFiles),
            GetFolderPath(SpecialFolder.ProgramFilesX86), GetFolderPath(SpecialFolder.CommonApplicationData),
            Path.Combine(local, @"Microsoft\Windows"), Path.Combine(local, @"Microsoft\WindowsApps"),
            Path.Combine(roaming, @"Microsoft\Windows"), Path.Combine(roaming, @"Microsoft\Protect"),
            Path.Combine(roaming, @"Microsoft\Crypto"), Path.Combine(local, @"Microsoft\Credentials"),
            Path.Combine(roaming, @"Microsoft\Credentials"), Path.Combine(local, @"Microsoft\Vault"),
        }
        // Other drives can hold a second Windows, store apps, or their own system folders.
        .Concat(_drives.SelectMany(d => new[]
        {
            "Windows", "Recovery", "System Volume Information", "$Recycle.Bin", "Boot", "EFI", "$WinREAgent", "$SysReset", "$WINDOWS.~BT",
            "$Windows.~WS", "Windows.old", "Documents and Settings", "Config.Msi", "WindowsApps", "WpSystem", "Program Files", "Program Files (x86)", "ProgramData",
        }.Select(n => d + n)))
        .Where(p => p.Length > 0).Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        _keepFolders = new[]
        {
            _users, _profile, Path.Combine(_profile, "AppData"), local, roaming, Path.Combine(_profile, @"AppData\LocalLow"),
            Path.Combine(local, "Microsoft"), Path.Combine(roaming, "Microsoft"), Path.Combine(local, "Packages"),
            Path.Combine(local, "Programs"), Path.Combine(local, "Temp"),
            GetFolderPath(SpecialFolder.MyDocuments), GetFolderPath(SpecialFolder.DesktopDirectory),
            GetFolderPath(SpecialFolder.MyPictures), GetFolderPath(SpecialFolder.MyMusic), GetFolderPath(SpecialFolder.MyVideos),
            Path.Combine(_profile, "Documents"), Path.Combine(_profile, "Desktop"), Path.Combine(_profile, "Pictures"),
            Path.Combine(_profile, "Downloads"), DownloadsFolder(), GetEnvironmentVariable("OneDrive") ?? "",
        }.Where(p => p.Length > 0).Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        _systemFiles = _drives.SelectMany(d => new[] { "hiberfil.sys", "pagefile.sys", "swapfile.sys", "bootmgr", "BOOTNXT", "DumpStack.log", "DumpStack.log.tmp" }
            .Select(n => d + n)).ToArray();

        // An install location as broad as a whole user folder says nothing useful, so ignore those.
        _programs = installedPrograms.Select(Normalize)
            .Where(p => !_keepFolders.Concat(_systemTrees).Any(k => IsSameOrInside(k, p))).ToArray();
    }

    public static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    public static bool IsSameOrInside(string path, string folder)
    {
        if (path.Equals(folder, StringComparison.OrdinalIgnoreCase)) return true;
        string prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether something the user picked in the explorer may go to the Recycle Bin.</summary>
    public GuardResult CheckRecycle(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            return Blocked("This is not a normal path on this drive.");
        path = Normalize(path);
        if (!_drives.Any(d => path.StartsWith(d, StringComparison.OrdinalIgnoreCase))) return Blocked("This is not on one of this PC's drives.");
        if (_drives.Contains(path, StringComparer.OrdinalIgnoreCase)) return Blocked("This is the whole drive.");

        if (path.Equals(_drive + "hiberfil.sys", StringComparison.OrdinalIgnoreCase))
            return Blocked("This is the hibernation file. You can turn hibernation off on the Cleanup page.");
        if (_systemFiles.Contains(path, StringComparer.OrdinalIgnoreCase) || _systemTrees.Any(t => IsSameOrInside(path, t)))
        {
            bool apps = _drives.Any(d => IsSameOrInside(path, d + "Program Files") || IsSameOrInside(path, d + "Program Files (x86)") || IsSameOrInside(path, d + "WindowsApps"));
            return apps
                ? new(Verdict.InstalledProgram, "Installed programs should be removed in Settings, so nothing is left broken.")
                : Blocked("Windows needs this.");
        }
        if (_keepFolders.Contains(path, StringComparer.OrdinalIgnoreCase))
            return Blocked("Windows needs this folder itself. You can remove things inside it.");
        if (_systemTrees.Concat(_keepFolders).Any(k => IsSameOrInside(k, path)))
            return Blocked("This contains folders that Windows needs.");
        if (IsSameOrInside(path, _users) && !IsSameOrInside(path, _profile))
            return Blocked("This belongs to another user or to all users.");
        if (Path.GetDirectoryName(path)!.Equals(_profile, StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(path).StartsWith("NTUSER", StringComparison.OrdinalIgnoreCase))
            return Blocked("Windows keeps your account settings in this file.");
        if (IsSameOrInside(Normalize(AppContext.BaseDirectory), path)) return Blocked("This app is running from here.");

        if (_programs.Any(p => IsSameOrInside(p, path)))
            return new(Verdict.InstalledProgram, "This holds an installed program. Remove it in Settings, so nothing is left broken.");
        if (_programs.Any(p => IsSameOrInside(path, p)))
            return new(Verdict.Warn, "This is part of an installed program, which may stop working without it.");
        return GuardResult.Ok;
    }

    /// <summary>Whether a category folder may be emptied. A mistake in the catalog must not reach a real folder.</summary>
    public bool IsCleanRootAllowed(CleanTarget target)
    {
        if (!Path.IsPathFullyQualified(target.Root) || target.Root.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        string root = Normalize(target.Root);
        if (target.MustBeRebuildable)
            return target.FilePattern is null && _drives.Any(d => root.StartsWith(d, StringComparison.OrdinalIgnoreCase)) && !IsSystemOrProgram(root) &&
                   !_systemTrees.Concat(_keepFolders).Any(k => IsSameOrInside(k, root)) && ProjectFolders.IsRebuildable(root);
        // Everything else in the catalog lives on the Windows drive.
        if (!root.StartsWith(_drive, StringComparison.OrdinalIgnoreCase) || root.Length <= _drive.Length) return false;

        // One exactly named file is fine anywhere, for example C:\Windows\MEMORY.DMP.
        if (target.FilePattern is { } pattern && pattern.IndexOfAny(['*', '?', '\\', '/']) < 0) return true;

        string temp = Normalize(Path.Combine(GetFolderPath(SpecialFolder.LocalApplicationData), "Temp"));
        return !_systemTrees.Concat(_keepFolders)
            .Where(k => !k.Equals(temp, StringComparison.OrdinalIgnoreCase))
            .Any(k => IsSameOrInside(k, root));
    }

    /// <summary>Belongs to Windows or to an installed program, so there is no point looking for projects there.</summary>
    internal bool IsSystemOrProgram(string path) =>
        _systemTrees.Any(t => IsSameOrInside(path, t)) || _programs.Any(p => IsSameOrInside(path, p));

    /// <summary>Downloads is often moved to another drive, and .NET has no name for it.</summary>
    private static string DownloadsFolder() =>
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders",
            "{374DE290-123F-4565-9164-39C4925E467B}", null) as string is { } path && Path.IsPathFullyQualified(path) ? path : "";

    private static GuardResult Blocked(string reason) => new(Verdict.Blocked, reason);
}
