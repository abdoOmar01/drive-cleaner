namespace Cleaner.Core.Engine;

/// <summary>Where the app keeps its own files. The installer uses a different folder, which it deletes when uninstalling.</summary>
public static class AppPaths
{
    /// <summary>For testing: use another folder, so nothing is shared with the real app.</summary>
    private static readonly string? Override = Environment.GetEnvironmentVariable("DRIVECLEANER_DATA_DIR") is { Length: > 0 } s ? s : null;

    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string Root { get; } = Override ?? Path.Combine(Local, "DriveCleaner");
    public static string Logs => Path.Combine(Root, "logs");
    public static string Settings => Path.Combine(Root, "settings.json");
    public static bool IsDefault => Override is null;

    /// <summary>Early versions were called C Drive Cleaner. Brings their logs along.</summary>
    public static void MoveOldFolder() { if (IsDefault) MoveOldFolder(Path.Combine(Local, "CDriveCleaner"), Root); }

    internal static void MoveOldFolder(string old, string current)
    {
        try { if (Directory.Exists(old) && !Directory.Exists(current)) Directory.Move(old, current); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* only logs, so starting matters more */ }
    }
}
