using Cleaner.Core.Engine;

namespace Cleaner.App.ViewModels;

/// <summary>One line of the summary shown after cleaning.</summary>
public sealed record ResultRow(string Name, string Freed, string? Note, bool Failed)
{
    public static ResultRow From(string name, CategoryResult r) =>
        new(name, r.Failed ? "Failed" : r.BytesFreed > 0 ? Format.Size(r.BytesFreed) : r is { Note: null, FilesDeleted: 0 } ? "Done" : "Nothing freed", r.Note, r.Failed);
}

public sealed record ResultsVm(string Heading, IReadOnlyList<ResultRow> Rows, string? Problem);
