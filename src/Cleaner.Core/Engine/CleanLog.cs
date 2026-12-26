namespace Cleaner.Core.Engine;

public interface ICleanLog
{
    void Write(string action, string item, string detail);
}

/// <summary>Records one run as a text file, one tab-separated line per item. Only the newest few are kept.</summary>
public sealed class FileCleanLog : ICleanLog, IDisposable
{
    private const int Keep = 10;
    private readonly StreamWriter _writer;
    private readonly Lock _gate = new();

    public string Path { get; }

    public FileCleanLog(string? folder = null)
    {
        folder ??= AppPaths.Logs;
        Directory.CreateDirectory(folder);
        Prune(folder, Keep - 1);
        Path = System.IO.Path.Combine(folder, $"clean-{DateTime.Now:yyyy-MM-dd-HHmmss-fff}.log");
        _writer = new StreamWriter(Path);
    }

    public void Write(string action, string item, string detail)
    {
        lock (_gate) _writer.WriteLine($"{DateTime.Now:HH:mm:ss}\t{action}\t{item}\t{detail}");
    }

    public void Dispose() { lock (_gate) _writer.Dispose(); }

    private static void Prune(string folder, int keep)
    {
        // Names start with the date, so sorting by name sorts by age.
        foreach (var old in Directory.GetFiles(folder, "clean-*.log").OrderDescending(StringComparer.Ordinal).Skip(keep))
        {
            try { File.Delete(old); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* open in an editor */ }
        }
    }
}
