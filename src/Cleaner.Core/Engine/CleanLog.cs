namespace Cleaner.Core.Engine;

public interface ICleanLog
{
    void Write(string action, string item, string detail);
}

/// <summary>Records every run in %LOCALAPPDATA%\CDriveCleaner\logs, one tab-separated line per item.</summary>
public sealed class FileCleanLog : ICleanLog, IDisposable
{
    private readonly StreamWriter _writer;
    private readonly Lock _gate = new();

    public static string Folder { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CDriveCleaner", "logs");

    public string Path { get; }

    public FileCleanLog(string? folder = null)
    {
        folder ??= Folder;
        Directory.CreateDirectory(folder);
        Path = System.IO.Path.Combine(folder, $"clean-{DateTime.Now:yyyy-MM-dd-HHmmss-fff}.log");
        _writer = new StreamWriter(Path);
    }

    public void Write(string action, string item, string detail)
    {
        lock (_gate) _writer.WriteLine($"{DateTime.Now:HH:mm:ss}\t{action}\t{item}\t{detail}");
    }

    public void Dispose() { lock (_gate) _writer.Dispose(); }
}
