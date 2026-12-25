using Cleaner.Core.Categories;
using Cleaner.Core.Engine;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cleaner.App.ViewModels;

/// <summary>One line under a category: a folder, or a single item the user can choose to keep.</summary>
public sealed partial class PartRow(string path, string size, long bytes = 0, bool canChoose = false, bool looksLikeWork = false, bool active = false) : ObservableObject
{
    public string Path { get; } = path;
    public string Size { get; } = size;
    public long Bytes { get; } = bytes;
    public bool CanChoose { get; } = canChoose;
    public bool LooksLikeWork { get; } = looksLikeWork;

    public string? Hint { get; } = looksLikeWork ? "Looks like a project or document" : active ? "Project in use" : null;

    [ObservableProperty] public partial bool IsIncluded { get; set; } = !looksLikeWork && !active;
}

public sealed partial class CategoryVm : ObservableObject
{
    /// <summary>Choices the user made by hand, remembered when scanning again.</summary>
    private readonly Dictionary<string, bool> _choices = new(StringComparer.OrdinalIgnoreCase);
    private CategorySize? _size;

    public CategoryVm(Category category)
    {
        Category = category;
        IsSelected = category.DefaultOn;
        Parts = category.Targets.Select(t => new PartRow(t.Display, "")).ToList();
    }

    public Category Category { get; }
    public string Name => Category.Name;
    public string Description => Category.Description;
    public bool NeedsAdmin => Category.NeedsAdmin;

    /// <summary>Null if unknown without administrator rights.</summary>
    public long? Bytes { get; private set; }

    [ObservableProperty] public partial bool IsSelected { get; set; }
    [ObservableProperty] public partial string SizeText { get; set; } = "";
    [ObservableProperty] public partial string? Note { get; set; }
    [ObservableProperty] public partial bool CanSelect { get; set; }
    [ObservableProperty] public partial IReadOnlyList<PartRow> Parts { get; set; }

    public bool WillClean => IsSelected && CanSelect;

    public void Show(CategorySize size)
    {
        _size = size;
        Parts = size.Parts.Count > 0
            ? size.Parts.Select(ToRow).ToList()
            : Category.Targets.Select(t => new PartRow(t.Display, "")).ToList();
        Update();
    }

    /// <summary>The category with the user's keep and remove choices applied.</summary>
    public Category WithChoices()
    {
        var single = Parts.Where(p => p.CanChoose).ToList();
        if (single.Count == 0) return Category;
        if (Category.Kind == CategoryKind.Projects)
            return Category with { Targets = single.Where(p => p.IsIncluded).Select(p => new CleanTarget(p.Path) { MustBeRebuildable = true }).ToList() };
        var keep = single.Where(p => !p.IsIncluded).Select(p => p.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var remove = single.Where(p => p is { IsIncluded: true, LooksLikeWork: true }).Select(p => p.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Category with { Targets = Category.Targets.Select(t => t with { Keep = keep, RemoveAnyway = remove }).ToList() };
    }

    private PartRow ToRow(SizePart part)
    {
        var row = new PartRow(part.Path, Format.Size(part.Bytes), part.Bytes, part.CanChoose, part.LooksLikeWork, part.ActiveProject);
        if (_choices.TryGetValue(part.Path, out bool included)) row.IsIncluded = included;
        row.PropertyChanged += (_, _) => { _choices[row.Path] = row.IsIncluded; Update(); };
        return row;
    }

    private void Update()
    {
        var kept = Parts.Where(p => p.CanChoose && !p.IsIncluded).ToList();
        Bytes = _size!.Bytes - kept.Sum(p => p.Bytes);
        CanSelect = Bytes is null or > 0;
        SizeText = Bytes switch { null => "Size unknown", 0 => kept.Count > 0 ? "Nothing ticked" : "Nothing to clean", { } b => Format.Size(b) };

        var notes = new List<string>();
        int work = kept.Count(p => p.LooksLikeWork);
        if (work > 0) notes.Add($"{Format.Count(work, "item looks like a project or document and is", "items look like projects or documents and are")} kept. See Details.");
        int active = kept.Count(p => p.Hint is not null && !p.LooksLikeWork);
        if (active > 0) notes.Add($"{Format.Count(active, "folder belongs", "folders belong")} to projects in use and {(active == 1 ? "is" : "are")} not ticked. See Details.");
        if (_size.RecentBytes > 0 && Category.Targets.Any(t => t.Age != AgeRule.None))
            notes.Add($"Another {Format.Size(_size.RecentBytes)} is too recent and will stay.");
        Note = notes.Count > 0 ? string.Join(" ", notes) : null;
        OnPropertyChanged(nameof(WillClean));
    }

    partial void OnIsSelectedChanged(bool value) => OnPropertyChanged(nameof(WillClean));
}

public sealed record GroupVm(string Title, string Hint, IReadOnlyList<CategoryVm> Items);
