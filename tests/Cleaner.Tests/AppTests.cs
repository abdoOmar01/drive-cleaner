using Cleaner.App.Services;
using Cleaner.App.ViewModels;
using Cleaner.Core.Categories;
using Cleaner.Core.Engine;

namespace Cleaner.Tests;

public sealed class AppTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private string SettingsFile => Path.Combine(_temp.Path, "settings.json");
    public void Dispose() => _temp.Dispose();

    private static Category Item(CategoryKind kind = CategoryKind.Files) => new("x", CategoryGroup.Junk, "X", "") { Kind = kind };

    [Fact]
    public void Ticks_and_kept_items_are_remembered()
    {
        string kept = _temp.File("kept.tmp"), other = _temp.File("other.tmp");
        CategorySize size = new(300, 0, [new(kept, 100, true), new(other, 200, true)]);

        var first = new CategoryVm(Item(), Settings.Load(SettingsFile));
        first.Show(size);
        first.IsSelected = true;
        first.Parts[0].IsIncluded = false;
        Assert.Equal(200, first.Bytes);

        var second = new CategoryVm(Item(), Settings.Load(SettingsFile));
        second.Show(size);
        Assert.True(second.IsSelected);
        Assert.Equal([false, true], second.Parts.Select(p => p.IsIncluded));
    }

    [Theory]
    [InlineData(CategoryKind.RecycleBin)]
    [InlineData(CategoryKind.Hibernation)]
    public void Risky_ticks_are_not_remembered(CategoryKind kind)
    {
        new CategoryVm(Item(kind), Settings.Load(SettingsFile)).IsSelected = true;
        Assert.False(new CategoryVm(Item(kind), Settings.Load(SettingsFile)).IsSelected);
    }

    [Fact]
    public void Choosing_to_remove_work_is_not_remembered()
    {
        CategorySize size = new(100, 0, [new(_temp.File("project.tmp"), 100, true, LooksLikeWork: true)]);
        var first = new CategoryVm(Item(), Settings.Load(SettingsFile));
        first.Show(size);
        Assert.False(first.Parts[0].IsIncluded);
        first.Parts[0].IsIncluded = true;

        var second = new CategoryVm(Item(), Settings.Load(SettingsFile));
        second.Show(size);
        Assert.False(second.Parts[0].IsIncluded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("{\"Ticks\":null,\"Kept\":null}")]
    public void Damaged_settings_mean_defaults(string content)
    {
        File.WriteAllText(SettingsFile, content);
        var settings = Settings.Load(SettingsFile);
        Assert.True(settings.AutoUpdate);
        Assert.Empty(settings.Ticks);
        Assert.Empty(settings.Kept);
    }

    [Fact]
    public void Only_the_newest_logs_are_kept()
    {
        string folder = _temp.Dir("logs");
        for (int i = 10; i < 25; i++) File.WriteAllText(Path.Combine(folder, $"clean-2020-01-{i}-000000-000.log"), "");
        string mine = _temp.File(@"logs\notes.txt");
        string current;
        using (var log = new FileCleanLog(folder)) current = log.Path;

        var left = Directory.GetFiles(folder, "clean-*.log");
        Assert.Equal(10, left.Length);
        Assert.Contains(current, left);
        Assert.Contains(left, f => f.Contains("2020-01-24"));
        Assert.DoesNotContain(left, f => f.Contains("2020-01-10"));
        Assert.True(File.Exists(mine));
    }

    [Fact]
    public void Old_data_folder_is_moved_once()
    {
        _temp.File(@"old\logs\a.log");
        string old = Path.Combine(_temp.Path, "old"), current = Path.Combine(_temp.Path, "new");
        AppPaths.MoveOldFolder(old, current);
        Assert.True(File.Exists(Path.Combine(current, "logs", "a.log")));

        _temp.File(@"old\logs\b.log"); // must not replace what is there now
        AppPaths.MoveOldFolder(old, current);
        Assert.True(File.Exists(Path.Combine(current, "logs", "a.log")));
        Assert.False(File.Exists(Path.Combine(current, "logs", "b.log")));
    }

    [Fact]
    public void Results_say_what_happened()
    {
        Assert.Equal("Failed", ResultRow.From("a", new("a", 0, 0, 0, "It broke", Failed: true)).Freed);
        Assert.Equal("Nothing freed", ResultRow.From("a", new("a", 0, 0, 0, "Skipped.")).Freed);
        Assert.Equal("2 KB", ResultRow.From("a", new("a", 2048, 1, 0)).Freed);
    }
}
