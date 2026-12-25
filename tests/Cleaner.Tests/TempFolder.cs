using System.Diagnostics;
using Cleaner.Core.Engine;

namespace Cleaner.Tests;

/// <summary>A throwaway folder on the Windows drive, removed after the test.</summary>
public sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp", "cleaner-tests", Guid.NewGuid().ToString("N"));

    public TempFolder() => Directory.CreateDirectory(Path);

    public string Dir(params string[] parts) =>
        Directory.CreateDirectory(System.IO.Path.Combine([Path, .. parts])).FullName;

    public string File(string relative, int size = 5000, int ageDays = 0)
    {
        string path = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, new byte[size]);
        if (ageDays > 0) Age(path, ageDays);
        return path;
    }

    public static void Age(string path, int days)
    {
        var time = DateTime.UtcNow.AddDays(-days);
        if (Directory.Exists(path)) { Directory.SetCreationTimeUtc(path, time); Directory.SetLastWriteTimeUtc(path, time); }
        else { System.IO.File.SetCreationTimeUtc(path, time); System.IO.File.SetLastWriteTimeUtc(path, time); }
    }

    /// <summary>Junctions, unlike symlinks, need no administrator rights.</summary>
    public static void Junction(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target])
            { CreateNoWindow = true, RedirectStandardOutput = true })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    public void Dispose()
    {
        // Links go first, on their own: .NET's recursive delete needs administrator rights for junctions.
        foreach (var d in Directory.GetDirectories(Path, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, MaxRecursionDepth = 1 }))
            if (new DirectoryInfo(d).LinkTarget is not null) Directory.Delete(d, false);
        foreach (var f in Directory.EnumerateFiles(Path, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            System.IO.File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(Path, true);
    }
}

public sealed class ListLog : ICleanLog
{
    public List<(string Action, string Item, string Detail)> Lines { get; } = [];
    public void Write(string action, string item, string detail) => Lines.Add((action, item, detail));
}
