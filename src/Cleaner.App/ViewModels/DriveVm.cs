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

public sealed class DrivesVm
{
    public IReadOnlyList<DriveVm> All { get; } = SystemTools.FixedDrives.Select(d => new DriveVm(d)).ToList();
    public int Columns => Math.Min(All.Count, 3);
    public void Refresh() { foreach (var drive in All) drive.Refresh(); }
}
