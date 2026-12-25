using Microsoft.Win32;

namespace Cleaner.Core.Safety;

internal static class InstalledPrograms
{
    /// <summary>Folders that programs registered as their install location.</summary>
    public static List<string> Locations()
    {
        var found = new List<string>();
        const string key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var list = root.OpenSubKey(key);
            if (list is null) continue;
            foreach (var name in list.GetSubKeyNames())
            {
                using var item = list.OpenSubKey(name);
                if (item?.GetValue("InstallLocation") is not string raw) continue;
                string path = raw.Trim().Trim('"');
                try { if (path.Length > 3 && Path.IsPathFullyQualified(path)) found.Add(PathGuard.Normalize(path)); }
                catch (ArgumentException) { /* malformed entry */ }
            }
        }
        return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
