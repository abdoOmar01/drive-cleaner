using System.Diagnostics;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Cleaner.Core.Tools;

/// <summary>Windows' own maintenance commands. All of these except the queries need administrator rights.</summary>
public static partial class SystemTools
{
    public static string Drive { get; } = Path.GetPathRoot(Environment.SystemDirectory)!;

    /// <summary>Internal and external hard drives and SSDs, Windows drive first. Not USB sticks, network or optical drives.</summary>
    public static IReadOnlyList<string> FixedDrives { get; } = DriveInfo.GetDrives()
        .Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.Name)
        .OrderByDescending(d => d.Equals(Drive, StringComparison.OrdinalIgnoreCase)).ThenBy(d => d).ToList();

    /// <summary>Free space on all fixed drives together.</summary>
    public static long TotalFreeSpace => FixedDrives.Select(d => new DriveInfo(d)).Where(d => d.IsReady).Sum(d => d.AvailableFreeSpace);

    public static long FreeSpace => new DriveInfo(Drive).AvailableFreeSpace;

    public static bool HasOldWindows => Directory.Exists(Drive + "Windows.old");

    /// <summary>Judged by the file itself: the registry setting is missing on PCs that never changed the default.</summary>
    public static bool HibernationOn => HibernationFileSize > 0;

    public static long HibernationFileSize
    {
        get
        {
            // The file cannot be opened, but the folder listing still shows its size.
            var file = Scanning.DiskScanner.FilesIn(Drive)
                .FirstOrDefault(f => Path.GetFileName(f.Path).Equals("hiberfil.sys", StringComparison.OrdinalIgnoreCase));
            return file?.Size ?? 0;
        }
    }

    /// <summary>An update has been staged and is waiting for a restart, so its files must stay.</summary>
    public static bool UpdateNeedsRestart
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
            return key is not null;
        }
    }

    public static void SetHibernation(bool on) => Run("powercfg.exe", ["/hibernate", on ? "on" : "off"], null, default);

    public static void CleanComponentStore(Action<int>? percent, CancellationToken cancel) =>
        Run("Dism.exe", ["/Online", "/Cleanup-Image", "/StartComponentCleanup", "/English"], line =>
        {
            if (Percent().Match(line) is { Success: true } m) percent?.Invoke((int)double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
        }, cancel);

    public static void CleanDeliveryOptimization(CancellationToken cancel) =>
        Run(@"WindowsPowerShell\v1.0\powershell.exe",
            ["-NoProfile", "-NonInteractive", "-Command", "$ErrorActionPreference='Stop'; Delete-DeliveryOptimizationCache -Force"], null, cancel);

    /// <summary>Runs something with services stopped, and starts again those that were running.</summary>
    public static void WithServicesPaused(IReadOnlyList<string> names, Action action)
    {
        var stopped = new List<string>();
        try
        {
            foreach (var name in names)
            {
                using var service = new ServiceController(name);
                if (service.Status == ServiceControllerStatus.Stopped) continue;
                stopped.Add(name);
                if (service.Status != ServiceControllerStatus.StopPending) service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
            }
            action();
        }
        finally
        {
            foreach (var name in Enumerable.Reverse(stopped))
            {
                using var service = new ServiceController(name);
                try { if (service.Status == ServiceControllerStatus.Stopped) service.Start(); }
                catch (InvalidOperationException) { /* Windows starts these on demand anyway */ }
            }
        }
    }

    private static void Run(string tool, string[] arguments, Action<string>? output, CancellationToken cancel)
    {
        // Full path, so an exe of the same name elsewhere can never run with administrator rights.
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, tool), arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        using var process = Process.Start(info)!;
        string last = "";
        void Read(object _, DataReceivedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            last = e.Data.Trim();
            output?.Invoke(last);
        }
        process.OutputDataReceived += Read;
        process.ErrorDataReceived += Read;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        // Not killed on cancel: stopping servicing half way is worse than waiting for it.
        process.WaitForExit();
        cancel.ThrowIfCancellationRequested();
        const int restartRequired = 3010;
        if (process.ExitCode is not (0 or restartRequired))
            throw new InvalidOperationException($"{Path.GetFileName(tool)} failed ({process.ExitCode}): {last}");
    }

    [GeneratedRegex(@"(\d+(?:\.\d+)?)%")]
    private static partial Regex Percent();
}
