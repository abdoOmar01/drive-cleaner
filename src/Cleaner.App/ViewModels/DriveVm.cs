using System.Collections.ObjectModel;
using System.IO;
using Cleaner.Core.Tools;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cleaner.App.ViewModels;

public sealed partial class DriveVm : ObservableObject
{
    public DriveVm(string root)
    {
        Root = root;
        Refresh();
    }

    public string Root { get; }
    public string Letter => Root[..2];
    [ObservableProperty] public partial string Label { get; set; } = "";
    [ObservableProperty] public partial double UsedShare { get; set; }
    [ObservableProperty] public partial string FreeText { get; set; } = "";
    [ObservableProperty] public partial string TotalText { get; set; } = "";
    [ObservableProperty] public partial bool IsLow { get; set; }

    public void Refresh()
    {
        try
        {
            var drive = new DriveInfo(Root);
            long free = drive.AvailableFreeSpace, total = drive.TotalSize;
            Label = drive.VolumeLabel.Length > 0 ? $"{Letter} {drive.VolumeLabel}" : Letter;
            UsedShare = 1 - (double)free / total;
            IsLow = UsedShare > 0.9;
            FreeText = $"{Format.Size(free)} free";
            TotalText = $"{Format.Size(total - free)} used of {Format.Size(total)}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { FreeText = "Not connected"; }
    }
}

public sealed partial class DrivesVm : ObservableObject
{
    public ObservableCollection<DriveVm> All { get; } = new(SystemTools.GetFixedDrives().Select(d => new DriveVm(d)));
    public int Columns => Math.Clamp(All.Count, 1, 3);
    public void Refresh() { foreach (var drive in All) drive.Refresh(); }

    /// <returns>True if a drive was plugged in or removed.</returns>
    public bool Update()
    {
        var now = SystemTools.GetFixedDrives();
        if (now.SequenceEqual(All.Select(d => d.Root))) return false;
        foreach (var gone in All.Where(d => !now.Contains(d.Root)).ToList()) All.Remove(gone);
        for (int i = 0; i < now.Count; i++)
            if (i >= All.Count || All[i].Root != now[i]) All.Insert(i, new(now[i]));
        OnPropertyChanged(nameof(Columns));
        return true;
    }
}
