namespace Cleaner.Core.Categories;

public enum CategoryGroup { Junk, Browsers, Developer, System, SystemTools, RecycleBin }

public enum CategoryKind { Files, Projects, RecycleBin, DeliveryOptimization, ComponentStore, Hibernation }

public enum AgeRule
{
    /// <summary>Everything in the folder goes.</summary>
    None,
    /// <summary>Each file is judged by its own age.</summary>
    PerFile,
    /// <summary>A folder stays whole if anything inside it is recent, so programs never lose half their files.</summary>
    PerTopLevelItem,
}

/// <summary>A folder whose contents can be removed. The folder itself always stays.</summary>
/// <param name="FilePattern">If set, only files directly in the folder that match are removed.</param>
public sealed record CleanTarget(string Root, string? FilePattern = null, AgeRule Age = AgeRule.None, TimeSpan MinAge = default)
{
    /// <summary>Full paths of top-level items the user wants to keep.</summary>
    public IReadOnlySet<string> Keep { get; init; } = new HashSet<string>();

    /// <summary>Full paths of items that look like someone's work but that the user chose to remove anyway.</summary>
    public IReadOnlySet<string> RemoveAnyway { get; init; } = new HashSet<string>();

    /// <summary>Only allowed if the project files that recreate this folder are still next to it.</summary>
    public bool MustBeRebuildable { get; init; }

    public string Display => FilePattern is null ? Root : Path.Combine(Root, FilePattern);
}

public sealed record Category(string Id, CategoryGroup Group, string Name, string Description)
{
    public CategoryKind Kind { get; init; } = CategoryKind.Files;
    /// <summary>The drive a Recycle Bin category belongs to, for example "D:\".</summary>
    public string Drive { get; init; } = "";
    /// <summary>False if the program this belongs to is not on this PC.</summary>
    public bool Available { get; init; } = true;
    public bool NeedsAdmin { get; init; }
    public bool DefaultOn { get; init; }
    public IReadOnlyList<CleanTarget> Targets { get; init; } = [];

    /// <summary>Process names that must not be running, and what to call them on screen.</summary>
    public IReadOnlyList<string> BlockedBy { get; init; } = [];
    public string BlockedByName { get; init; } = "";

    /// <summary>Services stopped while cleaning, then started again if they were running.</summary>
    public IReadOnlyList<string> PauseServices { get; init; } = [];
}
