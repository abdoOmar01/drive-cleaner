using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Cleaner.Core.Safety;
using Cleaner.Core.Scanning;
using Cleaner.Core.Tools;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cleaner.App.ViewModels;

/// <summary>A visible row: a folder (Node set) or a file. The tree is a flat list so columns line up and long folders stay fast.</summary>
public sealed partial class RowVm(string path, string name, long size, FolderNode? node, FolderNode? parent, int depth) : ObservableObject
{
    public string Path { get; } = path;
    public string Name { get; } = name;
    public FolderNode? Node { get; } = node;
    public FolderNode? Parent { get; } = parent;
    public int Depth { get; } = depth;
    public System.Windows.Thickness Indent => new(Depth * 18, 0, 0, 0);

    public long Size => Node?.Size ?? size;
    public long Files => Node?.Files ?? 1;
    public string SizeText => Node is { Unreadable: true } ? "Not readable" : Format.Size(Size);
    /// <summary>Share of the containing folder.</summary>
    public double Share => Parent is null ? 1 : Parent.Size > 0 ? Math.Clamp((double)Size / Parent.Size, 0, 1) : 0;
    public string ShareText => Parent is null || Node is { Unreadable: true } ? "" : Share is > 0 and < 0.01 ? "<1%" : Share.ToString("P0");
    public string Tip => Parent is null ? Path : $"{Path}\n{SizeText}, {Share:P1} of {Parent.FullPath}";
    public bool CanExpand => Node is { Unreadable: false, Files: > 0 };
    public string Glyph => Node is null ? "\uE7C3" : "\uE8B7";
    public string? Note => Node is { UnreadableInside: > 0 } n
        ? Format.Count(n.UnreadableInside, "folder inside could not be read", "folders inside could not be read") : null;

    [ObservableProperty] public partial bool IsExpanded { get; set; }

    public void Refresh() => OnPropertyChanged(string.Empty);
}

public sealed partial class ExplorerVm : ObservableObject
{
    private const string Prompt = "Scan the drive to see what is using space. Scanning changes nothing.";

    private sealed record Kept(FolderNode Root, List<FileItem> Largest, string Status);

    private readonly DrivesVm _drives;
    /// <summary>Finished scans, so going back to a drive does not need another.</summary>
    private readonly Dictionary<string, Kept> _scans = [];

    public ExplorerVm(DrivesVm drives)
    {
        _drives = drives;
        Drive = drives.All[0];
    }

    public ObservableCollection<DriveVm> Drives => _drives.All;
    [ObservableProperty] public partial DriveVm? Drive { get; set; }

    partial void OnDriveChanged(DriveVm? value) => ShowScan();

    /// <summary>Forgets drives that were removed, and moves off one that is gone.</summary>
    public void UpdateDrives()
    {
        foreach (var gone in _scans.Keys.Where(k => Drives.All(d => d.Root != k)).ToList()) _scans.Remove(gone);
        if (Drive is null || !Drives.Contains(Drive)) Drive = Drives.FirstOrDefault();
    }

    private const int MaxFilesShown = 300;
    private CancellationTokenSource? _stop;

    public ObservableCollection<RowVm> Rows { get; } = [];
    public ObservableCollection<RowVm> LargestFiles { get; } = [];

    /// <summary>Asks the user to confirm. Set by the view. The second value is an extra warning, if any.</summary>
    public Func<RowVm, string?, bool> Confirm { get; set; } = (_, _) => false;
    public Func<IntPtr> Owner { get; set; } = () => IntPtr.Zero;

    [ObservableProperty] public partial string Status { get; set; } = Prompt;
    [ObservableProperty] public partial string Reason { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RecycleCommand), nameof(ShowInExplorerCommand), nameof(CopyPathCommand))]
    public partial RowVm? Selected { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RecycleCommand))]
    public partial bool CanRecycleSelected { get; set; }

    [ObservableProperty] public partial bool IsProgram { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand), nameof(StopCommand), nameof(RecycleCommand))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; set; }
    public bool IsIdle => !IsBusy;

    private bool HasSelection => Selected is not null;
    private bool CanRecycle => IsIdle && CanRecycleSelected;

    partial void OnSelectedChanged(RowVm? value)
    {
        var check = value is null ? null : PathGuard.Default.CheckRecycle(value.Path);
        CanRecycleSelected = check?.Verdict is Verdict.Allowed or Verdict.Warn;
        IsProgram = check?.Verdict == Verdict.InstalledProgram;
        Reason = value is null ? "" : check!.Reason.Length > 0 ? check.Reason : value.Path;
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task Scan()
    {
        if (Drive is not { } drive) return;
        using var stop = _stop = new CancellationTokenSource();
        IsBusy = true;
        Status = "Scanning…";
        try
        {
            var progress = new Progress<ScanProgress>(p => { if (IsBusy && !stop.IsCancellationRequested) Status = $"Scanning… {p.Files:N0} files, {Format.Size(p.Bytes)}"; });
            var watch = Stopwatch.StartNew();
            var result = await DiskScanner.ScanAsync(drive.Root, 200, progress, stop.Token);
            var info = new DriveInfo(drive.Root);
            long rest = info.TotalSize - info.TotalFreeSpace - result.Root.Size;
            string unread = rest > 1L << 30
                ? $" The other {Format.Size(rest)} in use is in protected folders, or is needed by the file system itself." : "";
            string status = $"Found {result.Root.Files:N0} files using {Format.Size(result.Root.Size)} in {Format.Count(Math.Max(1, (long)Math.Round(watch.Elapsed.TotalSeconds)), "second", "seconds")}.{unread}";
            _scans[drive.Root] = new(result.Root, result.LargestFiles.ToList(), status);
            ShowScan();
        }
        catch (OperationCanceledException) { Status = "Scan stopped."; }
        catch (Exception e) { Status = "The scan failed: " + e.Message; }
        finally { _stop = null; IsBusy = false; _drives.Refresh(); }
    }

    private void ShowScan()
    {
        Selected = null;
        Rows.Clear();
        LargestFiles.Clear();
        if (Drive is null || !_scans.TryGetValue(Drive.Root, out var scan)) { Status = Prompt; return; }
        var root = new RowVm(scan.Root.FullPath, scan.Root.FullPath, 0, scan.Root, null, 0);
        Rows.Add(root);
        Toggle(root);
        foreach (var file in scan.Largest)
            LargestFiles.Add(new(file.Path, Path.GetFileName(file.Path), file.Size, null, scan.Root, 0));
        Status = scan.Status;
    }

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Stop() => _stop?.Cancel();

    [RelayCommand]
    public void Toggle(RowVm row)
    {
        int index = Rows.IndexOf(row);
        if (index < 0 || !row.CanExpand) return;
        if (row.IsExpanded)
        {
            row.IsExpanded = false;
            RemoveBelow(index);
            return;
        }
        row.IsExpanded = true;
        var node = row.Node!;
        var children = node.Folders
            .Select(f => new RowVm(Path.Combine(row.Path, f.Name), f.Name, 0, f, node, row.Depth + 1))
            .Concat(DiskScanner.FilesIn(row.Path).Take(MaxFilesShown)
                .Select(f => new RowVm(f.Path, Path.GetFileName(f.Path), f.Size, null, node, row.Depth + 1)))
            .OrderByDescending(r => r.Size);
        foreach (var child in children) Rows.Insert(++index, child);
    }

    private void RemoveBelow(int index)
    {
        int depth = Rows[index].Depth;
        while (index + 1 < Rows.Count && Rows[index + 1].Depth > depth) Rows.RemoveAt(index + 1);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ShowInExplorer()
    {
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Process.Start(new ProcessStartInfo(explorer, $"/select,\"{Selected!.Path}\""))?.Dispose();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void CopyPath()
    {
        try { System.Windows.Clipboard.SetText(Selected!.Path); }
        catch (System.Runtime.InteropServices.ExternalException) { Status = "Another program is using the clipboard. Try again."; }
    }

    [RelayCommand]
    private void OpenInstalledApps() =>
        Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true })?.Dispose();

    [RelayCommand(CanExecute = nameof(CanRecycle))]
    private async Task Recycle()
    {
        var row = Selected!;
        var check = PathGuard.Default.CheckRecycle(row.Path);
        if (!Confirm(row, check.Verdict == Verdict.Warn ? check.Reason : null)) return;

        IsBusy = true;
        Status = $"Moving {row.Name} to the Recycle Bin…";
        try
        {
            long size = row.Size, files = row.Files;
            if (!await RecycleBin.SendAsync(row.Path, PathGuard.Default, Owner()))
            {
                Status = $"{row.Name} was not completely removed. Scan again to see what is left.";
                return;
            }
            Forget(row, size, files);
            Status = $"Moved {row.Name} ({Format.Size(size)}) to the Recycle Bin. Empty the bin on the Cleanup page to free the space.";
        }
        catch (Exception e) { Status = $"Could not remove {row.Name}: {e.Message}"; }
        finally { IsBusy = false; _drives.Refresh(); }
    }

    private void Forget(RowVm row, long size, long files)
    {
        var parent = Rows.Count == 0 ? null : FindFolder(Rows[0].Node!, Path.GetDirectoryName(row.Path)!);
        var node = parent?.Folders.FirstOrDefault(f => f.Name.Equals(row.Name, StringComparison.OrdinalIgnoreCase));
        parent?.Subtract(size, files);
        if (node is not null) parent!.Folders.Remove(node);

        for (int i = Rows.Count - 1; i >= 0; i--)
            if (PathGuard.IsSameOrInside(Rows[i].Path, row.Path)) Rows.RemoveAt(i);
        for (int i = LargestFiles.Count - 1; i >= 0; i--)
            if (PathGuard.IsSameOrInside(LargestFiles[i].Path, row.Path)) LargestFiles.RemoveAt(i);
        if (Drive is not null && _scans.TryGetValue(Drive.Root, out var scan)) scan.Largest.RemoveAll(f => PathGuard.IsSameOrInside(f.Path, row.Path));
        foreach (var other in Rows.Concat(LargestFiles)) other.Refresh();
        Selected = null;
    }

    private static FolderNode? FindFolder(FolderNode root, string path)
    {
        FolderNode? node = root;
        foreach (var part in path[root.Name.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
            node = node?.Folders.FirstOrDefault(f => f.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
        return node;
    }
}
