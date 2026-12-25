using Cleaner.Core.Categories;
using Cleaner.Core.Safety;

namespace Cleaner.Tests;

public sealed class SafeDeleterTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly ListLog _log = new();
    public void Dispose() => _temp.Dispose();

    private SafeDeleter Deleter(Action<string>? before = null) => new(new PathGuard([]), _log, default) { BeforeOpen = before };

    [Fact]
    public void Empties_the_folder_but_keeps_it()
    {
        string root = _temp.Dir("root");
        _temp.File(@"root\a.txt");
        _temp.File(@"root\sub\deep\b.txt");
        File.SetAttributes(_temp.File(@"root\readonly.txt"), FileAttributes.ReadOnly);
        _temp.Dir("root", "empty");
        string outside = _temp.File("outside.txt");

        var deleter = Deleter();
        deleter.Empty(new(root));

        Assert.Empty(Directory.GetFileSystemEntries(root));
        Assert.True(File.Exists(outside));
        Assert.Equal(3, deleter.Stats.FilesDeleted);
        Assert.True(deleter.Stats.BytesFreed >= 15000);
        Assert.Equal(0, deleter.Stats.Skipped);
    }

    [Fact]
    public void Handles_long_and_awkward_names()
    {
        string root = _temp.Dir("root");
        string deep = root;
        while (deep.Length < 400) deep = Path.Combine(deep, new string('x', 50));
        Directory.CreateDirectory(@"\\?\" + deep);
        File.WriteAllText(@"\\?\" + Path.Combine(deep, "ends with dot."), "x");
        Deleter().Empty(new(root));
        Assert.Empty(Directory.GetFileSystemEntries(root));
    }

    [Fact]
    public void Removes_a_junction_without_touching_what_it_points_to()
    {
        string root = _temp.Dir("root");
        string precious = _temp.File(@"elsewhere\precious.txt");
        TempFolder.Junction(Path.Combine(root, "link"), Path.GetDirectoryName(precious)!);

        Deleter().Empty(new(root));

        Assert.True(File.Exists(precious));
        Assert.Empty(Directory.GetFileSystemEntries(root));
    }

    [Fact]
    public void Refuses_a_root_that_is_or_sits_under_a_junction()
    {
        string precious = _temp.File(@"elsewhere\inner\precious.txt");
        string link = Path.Combine(_temp.Path, "link");
        TempFolder.Junction(link, Path.Combine(_temp.Path, "elsewhere"));

        var deleter = Deleter();
        deleter.Empty(new(link));
        deleter.Empty(new(Path.Combine(link, "inner")));

        Assert.True(File.Exists(precious));
        Assert.Equal(2, deleter.Stats.Refused);
    }

    [Fact]
    public void Folder_swapped_for_a_junction_mid_run_is_not_followed()
    {
        string root = _temp.Dir("root");
        string sub = _temp.Dir("root", "sub");
        _temp.File(@"root\sub\a.txt");
        string precious = _temp.File(@"elsewhere\a.txt");

        // Swap after the listing, just before the folder is opened.
        bool swapped = false;
        Deleter(path =>
        {
            if (path != sub || swapped) return;
            swapped = true;
            Directory.Move(sub, Path.Combine(_temp.Path, "moved"));
            TempFolder.Junction(sub, Path.GetDirectoryName(precious)!);
        }).Empty(new(root));

        Assert.True(swapped);
        Assert.True(File.Exists(precious));
        Assert.Contains(_log.Lines, l => l.Action == "REFUSED" && l.Item == sub);
    }

    [Fact]
    public void Folder_cannot_be_swapped_while_its_contents_are_being_deleted()
    {
        string root = _temp.Dir("root");
        string sub = _temp.Dir("root", "sub");
        string inner = _temp.File(@"root\sub\a.txt");
        Exception? blocked = null;

        Deleter(path =>
        {
            if (path == inner) blocked = Record.Exception(() => Directory.Move(sub, Path.Combine(_temp.Path, "moved")));
        }).Empty(new(root));

        Assert.IsAssignableFrom<IOException>(blocked);
        Assert.Empty(Directory.GetFileSystemEntries(root));
    }

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.ReadWrite | FileShare.Delete)] // Windows alone would allow deleting this one
    public void Skips_files_in_use_and_carries_on(FileShare share)
    {
        string root = _temp.Dir("root");
        string locked = _temp.File(@"root\sub\locked.txt");
        string free = _temp.File(@"root\sub\free.txt");
        var deleter = Deleter();
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, share)) deleter.Empty(new(root));

        Assert.True(File.Exists(locked));
        Assert.False(File.Exists(free));
        Assert.Equal(1, deleter.Stats.InUse);
    }

    [Fact]
    public void Age_rule_keeps_a_whole_item_if_any_part_is_recent()
    {
        string root = _temp.Dir("root");
        string oldFile = _temp.File(@"root\old.txt", ageDays: 3);
        string freshFile = _temp.File(@"root\fresh.txt");
        // Unpacked from an archive: modified long ago, created just now.
        string unpacked = _temp.File(@"root\unpacked.txt");
        File.SetLastWriteTimeUtc(unpacked, DateTime.UtcNow.AddYears(-1));
        string mixedOld = _temp.File(@"root\mixed\old.txt", ageDays: 3);
        _temp.File(@"root\mixed\fresh.txt");
        TempFolder.Age(Path.Combine(root, "mixed"), 3);
        _temp.File(@"root\allold\x.txt", ageDays: 3);
        TempFolder.Age(Path.Combine(root, "allold"), 3);

        var deleter = Deleter();
        deleter.Empty(new(root, Age: AgeRule.PerTopLevelItem, MinAge: TimeSpan.FromHours(24)));

        Assert.False(File.Exists(oldFile));
        Assert.False(Directory.Exists(Path.Combine(root, "allold")));
        Assert.True(File.Exists(freshFile));
        Assert.True(File.Exists(unpacked));
        Assert.True(File.Exists(mixedOld));
        Assert.Equal(3, deleter.Stats.TooRecent);
    }

    [Fact]
    public void Per_file_age_and_name_patterns_are_respected()
    {
        string logs = _temp.Dir("logs");
        string oldLog = _temp.File(@"logs\sub\old.log", ageDays: 10), newLog = _temp.File(@"logs\sub\new.log");
        Deleter().Empty(new(logs, Age: AgeRule.PerFile, MinAge: TimeSpan.FromDays(7)));
        Assert.False(File.Exists(oldLog));
        Assert.True(File.Exists(newLog));

        string explorer = _temp.Dir("explorer");
        string thumb = _temp.File(@"explorer\thumbcache_1.db"), other = _temp.File(@"explorer\other.json"), nested = _temp.File(@"explorer\x\thumbcache_2.db");
        Deleter().Empty(new(explorer, "thumbcache_*.db"));
        Assert.False(File.Exists(thumb));
        Assert.True(File.Exists(other));
        Assert.True(File.Exists(nested));
    }
}
