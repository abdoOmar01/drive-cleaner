using Cleaner.Core.Categories;
using Cleaner.Core.Safety;
using static System.Environment;

namespace Cleaner.Tests;

public sealed class PathGuardTests
{
    private static readonly string Profile = GetFolderPath(SpecialFolder.UserProfile);
    private static readonly string Drive = Path.GetPathRoot(SystemDirectory)!;
    private readonly PathGuard _guard = new([Path.Combine(Profile, "SomeApp"), Profile, Drive, @"X:\Games\Installed"], [Drive, @"X:\"]);

    public static TheoryData<string> Protected() =>
    [
        Drive, Drive + "Windows", Drive + @"Windows\System32\kernel32.dll", Drive + @"WINDOWS\", Drive + @"Users\..\Windows",
        Drive + "Program Files", Drive + @"Program Files (x86)\Steam", Drive + "ProgramData", Drive + "Recovery",
        Drive + "pagefile.sys", Drive + "hiberfil.sys", Drive + "Users", Drive + @"Users\Public\x", Drive + "Windows.old",
        Profile, Profile + @"\AppData", Profile + @"\AppData\Local", Profile + @"\AppData\Roaming", Profile + @"\Documents",
        Profile + @"\Downloads", Profile + @"\NTUSER.DAT", Profile + @"\AppData\Local\Microsoft\Windows\Explorer",
        "relative", @"\\server\share\x", @"\\?\C:\Windows", @"Q:\stuff",
        @"X:\", @"X:\Windows\System32", @"X:\$RECYCLE.BIN\a", @"X:\System Volume Information", @"X:\pagefile.sys", @"X:\Program Files\App", @"X:\WindowsApps\y",
    ];

    [Theory, MemberData(nameof(Protected))]
    public void Explorer_refuses(string path) =>
        Assert.Contains(_guard.CheckRecycle(path).Verdict, new[] { Verdict.Blocked, Verdict.InstalledProgram });

    [Fact]
    public void Explorer_allows_ordinary_items()
    {
        foreach (var path in new[] { @"\Downloads\big.iso", @"\.android\avd", @"\AppData\Roaming\eden", @"\AppData\Local\Android" })
            Assert.Equal(Verdict.Allowed, _guard.CheckRecycle(Profile + path).Verdict);
        Assert.Equal(Verdict.Allowed, _guard.CheckRecycle(Drive + "eSupport").Verdict);
        foreach (var path in new[] { @"X:\Movies\a.mkv", @"X:\ROMs", @"X:\Users\old", @"X:\Windows stuff" })
            Assert.Equal(Verdict.Allowed, _guard.CheckRecycle(path).Verdict);
        Assert.Equal(Verdict.InstalledProgram, _guard.CheckRecycle(@"X:\Games").Verdict);
        Assert.Equal(Verdict.Warn, _guard.CheckRecycle(@"X:\Games\Installed\data.bin").Verdict);
    }

    [Fact]
    public void Installed_programs_are_recognised()
    {
        Assert.Equal(Verdict.InstalledProgram, _guard.CheckRecycle(Path.Combine(Profile, "SomeApp")).Verdict);
        Assert.Equal(Verdict.Warn, _guard.CheckRecycle(Path.Combine(Profile, @"SomeApp\Games\rom.bin")).Verdict);
        Assert.Equal(Verdict.Allowed, _guard.CheckRecycle(Path.Combine(Profile, "SomeAppData")).Verdict);
        Assert.Equal(Verdict.InstalledProgram, _guard.CheckRecycle(Drive + @"Program Files\App").Verdict);
    }

    [Fact]
    public void Every_catalog_folder_is_allowed_and_broad_folders_are_not()
    {
        foreach (var target in CategoryCatalog.All.SelectMany(c => c.Targets))
            Assert.True(_guard.IsCleanRootAllowed(target), target.Display);

        foreach (var root in new[] { Drive, Drive + "Windows", Profile, Profile + @"\AppData\Local", Profile + @"\Documents", Drive + "Users", @"X:\x", @"X:\", "x" })
            Assert.False(_guard.IsCleanRootAllowed(new(root)), root);
        Assert.False(_guard.IsCleanRootAllowed(new(Drive + "Windows", "*.dll")));
    }

    [Fact]
    public void Catalog_is_consistent()
    {
        var all = CategoryCatalog.All;
        Assert.Equal(all.Count, all.Select(c => c.Id).Distinct().Count());
        Assert.All(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady),
            d => Assert.Single(all, c => c.Kind == CategoryKind.RecycleBin && c.Drive == d.Name));
        Assert.DoesNotContain(all, c => c.DefaultOn && (c.NeedsAdmin || c.Group is CategoryGroup.Developer or CategoryGroup.RecycleBin));
        string windows = GetFolderPath(SpecialFolder.Windows), programData = GetFolderPath(SpecialFolder.CommonApplicationData);
        // The helper may run as a different administrator, so its folders must not depend on the user.
        foreach (var t in all.Where(c => c.NeedsAdmin).SelectMany(c => c.Targets))
            Assert.True(PathGuard.IsSameOrInside(t.Root, windows) || PathGuard.IsSameOrInside(t.Root, programData), t.Root);
    }

    [Fact]
    public void Helper_accepts_only_known_admin_categories()
    {
        Assert.Equal(["wintemp", "winlogs"], CategoryCatalog.ResolveElevated(["wintemp", "winlogs", "wintemp"]).Select(c => c.Id));
        foreach (var bad in new[] { "temp", "nope", "", @"C:\Windows", "WINTEMP" })
            Assert.Throws<ArgumentException>(() => CategoryCatalog.ResolveElevated(["wintemp", bad]));
    }
}
