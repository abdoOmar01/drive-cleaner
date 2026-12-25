using System.Diagnostics;
using Cleaner.Core.Categories;
using Cleaner.Core.Engine;
using Cleaner.Core.Scanning;

namespace Cleaner.Tests;

public sealed class ScanTests : IDisposable
{
    private readonly TempFolder _temp = new();
    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Totals_and_largest_files_are_right_and_links_are_not_followed()
    {
        _temp.File(@"a\big.bin", 1_000_000);
        _temp.File(@"a\b\mid.bin", 500_000);
        _temp.File("small.bin", 20_000);
        TempFolder.Junction(Path.Combine(_temp.Path, "loop"), _temp.Path);

        var result = await DiskScanner.ScanAsync(_temp.Path, 2, null, default);

        Assert.Equal(3, result.Root.Files);
        Assert.InRange(result.Root.Size, 1_520_000, 1_520_000 + 3 * 65536);
        Assert.Equal("a", result.Root.Folders[0].Name);
        Assert.Equal(["big.bin", "mid.bin"], result.LargestFiles.Select(f => Path.GetFileName(f.Path)));
        Assert.Equal(Path.Combine(_temp.Path, "a", "b"), result.Root.Folders[0].Folders[0].FullPath);

        long before = result.Root.Size;
        result.Root.Folders[0].Folders[0].Subtract(100, 1);
        Assert.Equal(before - 100, result.Root.Size);
    }

    [Fact]
    public async Task Sparse_files_count_only_the_space_they_use()
    {
        string path = _temp.File("sparse.bin", 0);
        using (var p = Process.Start(new ProcessStartInfo("fsutil", ["sparse", "setflag", path]) { CreateNoWindow = true })!) p.WaitForExit();
        using (var f = File.OpenWrite(path)) f.SetLength(100_000_000);
        var result = await DiskScanner.ScanAsync(_temp.Path, 5, null, default);
        Assert.InRange(result.Root.Size, 0, 1_000_000);
    }

    [Fact]
    public async Task Can_be_cancelled()
    {
        using var stop = new CancellationTokenSource();
        var scan = DiskScanner.ScanAsync(Environment.GetFolderPath(Environment.SpecialFolder.Windows), 5, null, stop.Token);
        stop.CancelAfter(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan);
    }

    [Fact]
    public void Estimate_matches_what_cleaning_frees()
    {
        string root = _temp.Dir("root");
        _temp.File(@"root\old.bin", 100_000, ageDays: 3);
        _temp.File(@"root\new.bin", 300_000);
        var category = new Category("test", CategoryGroup.Junk, "Test", "")
        {
            Targets = [new(root, Age: AgeRule.PerTopLevelItem, MinAge: TimeSpan.FromHours(24)), new(Path.Combine(_temp.Path, "missing"))],
        };

        var size = CleanEngine.Measure(category, default);
        var result = new CleanEngine(new([]), new ListLog()).Clean(category, null, default);

        Assert.True(size.Bytes >= 100_000);
        Assert.True(size.RecentBytes >= 300_000);
        Assert.Equal(size.Bytes, result.BytesFreed);
        Assert.False(result.Failed);
    }

    [Fact]
    public void Blocked_while_a_program_is_running()
    {
        string file = _temp.File(@"root\x.bin");
        var category = new Category("test", CategoryGroup.Junk, "Test", "")
        {
            Targets = [new(Path.GetDirectoryName(file)!)],
            BlockedBy = [Process.GetCurrentProcess().ProcessName], BlockedByName = "the test runner",
        };
        var result = new CleanEngine(new([]), new ListLog()).Clean(category, null, default);
        Assert.Contains("the test runner", result.Note);
        Assert.True(File.Exists(file));
    }
}
