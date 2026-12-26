using System.IO;
using System.Text.Json;
using Cleaner.Core.Engine;

namespace Cleaner.App.Services;

/// <summary>What the app remembers between runs. A missing or damaged file just means the defaults.</summary>
public sealed class Settings
{
    public bool AutoUpdate { get; set; } = true;

    /// <summary>Categories the user ticked or unticked, by ID.</summary>
    public Dictionary<string, bool> Ticks { get; set; } = [];

    /// <summary>Single items the user chose to keep.</summary>
    public HashSet<string> Kept { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    private string _path = "";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static Settings Load(string path)
    {
        Settings? settings = null;
        try { if (File.Exists(path)) settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        settings ??= new();
        settings.Ticks ??= [];
        // The file does not store that these compare without case.
        settings.Kept = new(settings.Kept ?? [], StringComparer.OrdinalIgnoreCase);
        settings._path = path;
        return settings;
    }

    public void Save()
    {
        try
        {
            Kept.RemoveWhere(p => !Path.Exists(p));
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            // Written beside the old file first, so a crash cannot leave half a file.
            File.WriteAllText(_path + ".new", JsonSerializer.Serialize(this, Options));
            File.Move(_path + ".new", _path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* forgetting a choice is not worth an error */ }
    }
}
