using Cleaner.Core.Categories;
using Cleaner.Core.Engine;
using Cleaner.Core.Safety;

namespace Cleaner.Tests;

public sealed class KeepWorkTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly ListLog _log = new();
    public void Dispose() => _temp.Dispose();

    private CleanTarget OldTemp()
    {
        string root = _temp.Dir("root");
        _temp.File(@"root\project\package.json", ageDays: 5);
        _temp.File(@"root\nested\inner\.gitignore", ageDays: 5);
        _temp.File(@"root\report.docx", ageDays: 5);
        _temp.File(@"root\junk\x.tmp", ageDays: 5);
        _temp.File(@"root\chosen.tmp", ageDays: 5);
        foreach (var d in Directory.GetDirectories(root, "*", SearchOption.AllDirectories)) TempFolder.Age(d, 5);
        return new(root, Age: AgeRule.PerTopLevelItem, MinAge: TimeSpan.FromHours(24));
    }

    private string[] Left(CleanTarget target) =>
        Directory.GetFileSystemEntries(target.Root).Select(p => Path.GetFileName(p)!).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void Projects_and_documents_stay_by_default()
    {
        var target = OldTemp();
        new SafeDeleter(new PathGuard([]), _log, default).Empty(target);
        Assert.Equal(["nested", "project", "report.docx"], Left(target));
        Assert.True(File.Exists(Path.Combine(target.Root, @"project\package.json")));
    }

    [Fact]
    public void User_choices_win_both_ways()
    {
        var target = OldTemp();
        new SafeDeleter(new PathGuard([]), _log, default).Empty(target with
        {
            Keep = new HashSet<string> { Path.Combine(target.Root, "chosen.tmp") },
            RemoveAnyway = new HashSet<string> { Path.Combine(target.Root, "project") },
        });
        Assert.Equal(["chosen.tmp", "nested", "report.docx"], Left(target));
    }

    [Fact]
    public void Scan_lists_every_item_that_looks_like_work()
    {
        var category = new Category("t", CategoryGroup.Junk, "T", "") { Targets = [OldTemp()] };
        var size = CleanEngine.Measure(category, default);
        Assert.Equal(3, size.Parts.Count(p => p is { LooksLikeWork: true, CanChoose: true }));
        Assert.Equal(size.Bytes, size.Parts.Sum(p => p.Bytes));

        // Admin categories cannot offer choices, so work is left out of the estimate as well.
        var admin = CleanEngine.Measure(category with { NeedsAdmin = true }, default);
        Assert.DoesNotContain(admin.Parts, p => p.LooksLikeWork);
        Assert.True(admin.Bytes < size.Bytes);
    }
}
