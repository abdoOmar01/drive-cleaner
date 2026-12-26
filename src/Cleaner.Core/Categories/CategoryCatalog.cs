using static System.Environment;
using Cleaner.Core.Tools;

namespace Cleaner.Core.Categories;

/// <summary>Every category the app can clean. Nothing outside these folders is ever cleaned automatically.</summary>
public static class CategoryCatalog
{
    private static readonly TimeSpan OneDay = TimeSpan.FromHours(24);
    private static readonly TimeSpan OneWeek = TimeSpan.FromDays(7);

    private static readonly IReadOnlyList<Category> Fixed = Build();

    public static IReadOnlyList<Category> All => [.. Fixed, .. RecycleBins()];

    /// <summary>One per drive that is connected right now.</summary>
    public static IEnumerable<Category> RecycleBins() => SystemTools.GetFixedDrives().Select(drive =>
        new Category("recyclebin-" + char.ToLowerInvariant(drive[0]), CategoryGroup.RecycleBin,
            $"Recycle Bin on {drive[..2]}", "Items in it can no longer be restored.")
        {
            Kind = CategoryKind.RecycleBin, Drive = drive,
        });

    public static Category? Find(string id) => All.FirstOrDefault(c => c.Id == id);

    /// <summary>Resolves IDs for the admin helper. Anything unknown, or not an admin category, is an error.</summary>
    public static IReadOnlyList<Category> ResolveElevated(IEnumerable<string> ids) =>
        ids.Distinct().Select(id => Find(id) is { NeedsAdmin: true } c
            ? c : throw new ArgumentException($"Not an administrator category: '{id}'")).ToList();

    private static List<Category> Build()
    {
        string local = GetFolderPath(SpecialFolder.LocalApplicationData);
        string profile = GetFolderPath(SpecialFolder.UserProfile);
        string windows = GetFolderPath(SpecialFolder.Windows);
        string programData = GetFolderPath(SpecialFolder.CommonApplicationData);

        return
        [
            new("temp", CategoryGroup.Junk, "Temporary files",
                "Left behind by programs and installers. Anything touched in the last 24 hours stays.")
            {
                DefaultOn = true,
                Targets = [new(Path.Combine(local, "Temp"), Age: AgeRule.PerTopLevelItem, MinAge: OneDay)],
            },
            new("crash", CategoryGroup.Junk, "Crash dumps and error reports",
                "Diagnostic files saved when a program crashed.")
            {
                DefaultOn = true,
                Targets =
                [
                    new(Path.Combine(local, "CrashDumps")),
                    new(Path.Combine(local, @"Microsoft\Windows\WER\ReportArchive")),
                    new(Path.Combine(local, @"Microsoft\Windows\WER\ReportQueue")),
                ],
            },
            new("thumbs", CategoryGroup.Junk, "Thumbnail and shader caches",
                "Windows and your games rebuild these as needed. Games may stutter briefly the first time.")
            {
                DefaultOn = true,
                Targets =
                [
                    new(Path.Combine(local, @"Microsoft\Windows\Explorer"), "thumbcache_*.db"),
                    new(Path.Combine(local, "D3DSCache")),
                    new(Path.Combine(local, @"NVIDIA\DXCache")),
                    new(Path.Combine(local, @"NVIDIA\GLCache")),
                    new(Path.Combine(local, @"AMD\DxCache")),
                    new(Path.Combine(local, @"AMD\DxcCache")),
                ],
            },

            Chromium("edge", "Microsoft Edge", "msedge", Path.Combine(local, @"Microsoft\Edge\User Data")),
            Chromium("chrome", "Google Chrome", "chrome", Path.Combine(local, @"Google\Chrome\User Data")),
            new("firefox", CategoryGroup.Browsers, "Firefox cache", BrowserText)
            {
                Available = Directory.Exists(Path.Combine(local, @"Mozilla\Firefox\Profiles")),
                DefaultOn = true, BlockedBy = ["firefox"], BlockedByName = "Firefox",
                Targets = SubFolders(Path.Combine(local, @"Mozilla\Firefox\Profiles"))
                    .SelectMany(p => new[] { "cache2", "startupCache", "shader-cache" }.Select(n => new CleanTarget(Path.Combine(p, n))))
                    .ToList(),
            },

            new("npm", CategoryGroup.Developer, "npm download cache", "Packages download again when you next install them.")
            {
                Targets =
                [
                    new(Path.Combine(local, @"npm-cache\_cacache")),
                    new(Path.Combine(local, @"npm-cache\_logs")),
                ],
            },
            new("npx", CategoryGroup.Developer, "npx tools", "Tools run with npx download again on next use.")
            {
                BlockedBy = ["node"], BlockedByName = "all Node.js programs",
                Targets = [new(Path.Combine(local, @"npm-cache\_npx"))],
            },
            new("pip", CategoryGroup.Developer, "pip download cache", "Python packages download again when you next install them.")
            {
                Targets = [new(Path.Combine(local, @"pip\cache"))],
            },
            new("nuget", CategoryGroup.Developer, "NuGet packages", ".NET projects download their packages again on the next build.")
            {
                BlockedBy = ["devenv", "dotnet", "MSBuild", "VBCSCompiler", "rider64", "Microsoft.CodeAnalysis.LanguageServer"],
                BlockedByName = "Visual Studio and other .NET tools",
                Targets = [new(Path.Combine(profile, @".nuget\packages")), new(Path.Combine(local, @"NuGet\v3-cache"))],
            },
            new("gradle", CategoryGroup.Developer, "Gradle caches", "Android and Java projects download everything again, so the next build is slow.")
            {
                BlockedBy = ["studio64", "idea64", "java", "javaw"], BlockedByName = "Android Studio and all Java programs",
                Targets = [new(Path.Combine(profile, @".gradle\caches")), new(Path.Combine(profile, @".gradle\wrapper\dists"))],
            },
            new("projects", CategoryGroup.Developer, "Build files in projects",
                "Folders such as node_modules and obj, on all drives. Each project recreates them on its next install or build. Projects changed in the last two weeks start unticked.")
            {
                Kind = CategoryKind.Projects, BlockedBy = ["studio64", "devenv"], BlockedByName = "Android Studio and Visual Studio",
            },

            new("wintemp", CategoryGroup.System, "Windows temporary files", "Left behind by installers and services. Anything touched in the last 24 hours stays.")
            {
                NeedsAdmin = true,
                Targets = [new(Path.Combine(windows, "Temp"), Age: AgeRule.PerTopLevelItem, MinAge: OneDay)],
            },
            new("winlogs", CategoryGroup.System, "Old Windows logs and crash dumps", "Setup and servicing logs older than a week, and system crash reports.")
            {
                NeedsAdmin = true,
                Targets =
                [
                    .. new[] { "CBS", "DISM", "MoSetup", "NetSetup", "WindowsUpdate" }
                        .Select(n => new CleanTarget(Path.Combine(windows, "Logs", n), Age: AgeRule.PerFile, MinAge: OneWeek)),
                    new(Path.Combine(windows, "Minidump")),
                    new(Path.Combine(windows, "LiveKernelReports"), Age: AgeRule.PerFile, MinAge: OneWeek),
                    new(windows, "MEMORY.DMP"),
                    new(Path.Combine(programData, @"Microsoft\Windows\WER\ReportArchive")),
                    new(Path.Combine(programData, @"Microsoft\Windows\WER\ReportQueue")),
                ],
            },
            new("winupdate", CategoryGroup.System, "Windows Update downloads", "Installer files for updates. Windows downloads again anything it still needs.")
            {
                NeedsAdmin = true, PauseServices = ["wuauserv", "bits"],
                Targets = [new(Path.Combine(windows, @"SoftwareDistribution\Download"))],
            },
            new("delivery", CategoryGroup.System, "Delivery Optimization files", "Update files kept to share with other PCs.")
            {
                NeedsAdmin = true, Kind = CategoryKind.DeliveryOptimization,
            },

            new("components", CategoryGroup.SystemTools, "Old Windows components", "Windows removes replaced versions of its own files. This can take 10 minutes or more.")
            {
                NeedsAdmin = true, Kind = CategoryKind.ComponentStore,
            },
            new("hibernation", CategoryGroup.SystemTools, "Hibernation file", "Turns off Hibernate and Fast Startup. You can turn them back on here at any time.")
            {
                NeedsAdmin = true, Kind = CategoryKind.Hibernation,
            },
        ];
    }

    private const string BrowserText = "Cached page files only. Passwords, cookies, history and tabs are not touched.";

    private static Category Chromium(string id, string name, string process, string userData)
    {
        string[] perProfile = ["Cache", "Code Cache", "GPUCache", "DawnGraphiteCache", "DawnWebGPUCache"];
        string[] shared = ["ShaderCache", "GrShaderCache", "GraphiteDawnCache"];
        var profiles = SubFolders(userData).Where(p => Path.GetFileName(p) is var n &&
            (n == "Default" || n == "Guest Profile" || n.StartsWith("Profile ", StringComparison.Ordinal)));
        return new Category(id, CategoryGroup.Browsers, name + " cache", BrowserText)
        {
            Available = Directory.Exists(userData),
            DefaultOn = true, BlockedBy = [process], BlockedByName = name,
            Targets =
            [
                .. profiles.SelectMany(p => perProfile.Select(n => new CleanTarget(Path.Combine(p, n)))),
                .. shared.Select(n => new CleanTarget(Path.Combine(userData, n))),
            ],
        };
    }

    private static string[] SubFolders(string path)
    {
        try { return Directory.Exists(path) ? Directory.GetDirectories(path) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
