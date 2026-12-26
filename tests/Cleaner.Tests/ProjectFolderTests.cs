using Cleaner.Core.Categories;
using Cleaner.Core.Engine;
using Cleaner.Core.Safety;
using Cleaner.Core.Scanning;

namespace Cleaner.Tests;

public sealed class ProjectFolderTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly ListLog _log = new();
    private readonly PathGuard _guard = new([]);
    public void Dispose() => _temp.Dispose();

    private string At(string relative) => Path.Combine(_temp.Path, relative);

    [Fact]
    public void Finds_only_folders_that_can_be_recreated()
    {
        _temp.File(@"web\package.json"); _temp.File(@"web\package-lock.json");
        _temp.File(@"web\node_modules\dep\node_modules\x\index.js");
        _temp.File(@"nolock\package.json"); _temp.File(@"nolock\node_modules\x.js");
        _temp.File(@"plain\node_modules\x.js"); _temp.File(@"plain\obj\model.obj"); _temp.File(@"plain\build\intermediates\x");
        _temp.File(@"net\App.csproj"); _temp.File(@"net\obj\a.cache"); _temp.File(@"net\bin\App.exe");
        _temp.File(@"droid\app\build.gradle.kts"); _temp.File(@"droid\app\build\intermediates\x"); _temp.File(@"droid\app\build\outputs\my.apk");

        var found = ProjectFolders.Find([_temp.Path], _guard, default).Select(f => Path.GetRelativePath(_temp.Path, f.Path)).Order();

        Assert.Equal([@"droid\app\build\intermediates", @"net\obj", @"web\node_modules"], found);
    }

    [Fact]
    public void Projects_changed_recently_are_marked_active()
    {
        foreach (var name in new[] { "old", "fresh" })
        {
            _temp.File($@"{name}\package.json", ageDays: 60);
            _temp.File($@"{name}\yarn.lock", ageDays: 60);
            _temp.File($@"{name}\src\deep\main.js", ageDays: name == "old" ? 60 : 0);
            _temp.File($@"{name}\node_modules\x.js"); // new files here do not count
        }
        var found = ProjectFolders.Find([_temp.Path], _guard, default).ToDictionary(f => f.Path, f => f.Active);
        Assert.False(found[At(@"old\node_modules")]);
        Assert.True(found[At(@"fresh\node_modules")]);
    }

    [Fact]
    public void Cleaning_empties_the_folder_and_nothing_else()
    {
        string source = _temp.File(@"web\src\main.js"), manifest = _temp.File(@"web\package.json");
        _temp.File(@"web\package-lock.json"); _temp.File(@"web\node_modules\a\b.js", 3_000_000);
        string shared = _temp.File(@"shared-lib\index.js");
        TempFolder.Junction(At(@"web\node_modules\shared"), At("shared-lib")); // how npm links local packages

        var size = CleanEngine.MeasureProjects([_temp.Path], _guard, default);
        var part = Assert.Single(size.Parts);
        Assert.True(part is { CanChoose: true, ActiveProject: true });

        var category = new Category("t", CategoryGroup.Developer, "T", "") { Targets = [new(part.Path) { MustBeRebuildable = true }] };
        var result = new CleanEngine(_guard, _log).Clean(category, null, default);

        Assert.Equal(size.Bytes, result.BytesFreed);
        Assert.Empty(Directory.GetFileSystemEntries(part.Path));
        Assert.All(new[] { source, manifest, shared }, f => Assert.True(File.Exists(f)));
    }

    [Fact]
    public void Refuses_if_the_project_files_are_gone_or_it_is_another_folder()
    {
        _temp.File(@"web\package.json");
        string dep = _temp.File(@"web\node_modules\a.js"), source = _temp.File(@"web\src\main.js");
        var deleter = new SafeDeleter(_guard, _log, default);
        deleter.Empty(new(At(@"web\node_modules")) { MustBeRebuildable = true }); // no lock file
        deleter.Empty(new(At(@"web\src")) { MustBeRebuildable = true });
        deleter.Empty(new(_temp.Path[..3]) { MustBeRebuildable = true });
        Assert.Equal(3, deleter.Stats.Refused);
        Assert.True(File.Exists(dep) && File.Exists(source));
    }
}
