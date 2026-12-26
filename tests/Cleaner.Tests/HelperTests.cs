using System.ComponentModel;
using System.IO.Pipes;
using Cleaner.App.Elevation;
using Cleaner.Core.Categories;
using Cleaner.Core.Engine;
using Cleaner.Core.Safety;

namespace Cleaner.Tests;

/// <summary>The conversation between the app and its administrator helper, with both ends in this process.</summary>
public sealed class HelperTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly PathGuard _guard = new([]);
    private Task<int>? _helper;
    public void Dispose() => _temp.Dispose();

    private sealed class Reports : IProgress<CleanProgress>
    {
        public List<CleanProgress> Items { get; } = [];
        public void Report(CleanProgress value) { lock (Items) Items.Add(value); }
    }

    private sealed class ActionLog(Action<string> written) : ICleanLog
    {
        public void Write(string action, string item, string detail) => written(action);
    }

    private Category Folder(string id, int files)
    {
        string root = _temp.Dir(id);
        for (int i = 0; i < files; i++) File.WriteAllText(Path.Combine(root, $"{i}.tmp"), "x");
        return new(id, CategoryGroup.System, "Folder " + id, "") { NeedsAdmin = true, Targets = [new(root)] };
    }

    private int Start(string pipe, string tasks, params Category[] categories)
    {
        _helper = Task.Run(() => ElevatedHelper.Run(pipe, tasks.Split(','), ids => ids.Select(id => categories.Single(c => c.Id == id)).ToList(), _guard));
        return Environment.ProcessId;
    }

    private int Left(string id) => Directory.GetFiles(Path.Combine(_temp.Path, id)).Length;

    [Fact]
    public async Task Reports_progress_results_and_log_lines()
    {
        Category a = Folder("a", 20), b = Folder("b", 5);
        var progress = new Reports();
        var log = new ListLog();
        var outcome = await ElevatedRunner.RunAsync(["a", "b"], log, progress, default, (pipe, tasks) => Start(pipe, tasks, a, b));

        Assert.False(outcome.Declined);
        Assert.Null(outcome.Problem);
        Assert.Equal([("a", 20L), ("b", 5L)], outcome.Results.Select(r => (r.Id, r.FilesDeleted)));
        Assert.Contains(progress.Items, p => p.Name == "Folder b");
        Assert.Equal(25, log.Lines.Count(l => l.Action == "DELETED"));
        Assert.Equal(0, Left("a") + Left("b"));
        Assert.Equal(0, await _helper!);
    }

    [Fact]
    public async Task Stop_ends_between_files()
    {
        Category a = Folder("a", 4000), b = Folder("b", 1);
        using var stop = new CancellationTokenSource();
        var log = new ActionLog(action => { if (action == "DELETED") stop.Cancel(); });
        var outcome = await ElevatedRunner.RunAsync(["a", "b"], log, null, stop.Token, (pipe, tasks) => Start(pipe, tasks, a, b));

        Assert.Null(outcome.Problem);
        var result = Assert.Single(outcome.Results);
        Assert.True(result.Stopped);
        Assert.InRange(result.FilesDeleted, 1, 3999);
        Assert.Equal(4000 - result.FilesDeleted, Left("a"));
        Assert.Equal(1, Left("b"));
    }

    [Fact]
    public async Task Stops_if_the_app_goes_away()
    {
        var a = Folder("a", 4000);
        string name = "cleaner-test-" + Guid.NewGuid().ToString("N");
        using (var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        {
            Start(name, "a", a);
            await pipe.WaitForConnectionAsync();
            using var reader = new StreamReader(pipe, leaveOpen: true);
            for (int i = 0; i < 5; i++) await reader.ReadLineAsync();
        }
        Assert.NotEqual(0, await _helper!.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.True(Left("a") > 0);
    }

    [Fact]
    public async Task Unknown_tasks_and_a_declined_prompt_do_nothing()
    {
        var outcome = await ElevatedRunner.RunAsync(["made-up"], new ListLog(), null, default, (pipe, tasks) =>
        {
            _helper = Task.Run(() => ElevatedHelper.Run(pipe, tasks.Split(',')));
            return Environment.ProcessId;
        });
        Assert.Contains("made-up", outcome.Problem);
        Assert.Empty(outcome.Results);

        const int cancelled = 1223;
        Assert.True((await ElevatedRunner.RunAsync(["a"], new ListLog(), null, default, (_, _) => throw new Win32Exception(cancelled))).Declined);
    }

    [Fact]
    public async Task Refuses_an_answer_from_another_process()
    {
        var a = Folder("a", 3);
        var outcome = await ElevatedRunner.RunAsync(["a"], new ListLog(), null, default, (pipe, tasks) =>
        {
            using var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            client.Connect(5000);
            return Environment.ProcessId + 1;
        });
        Assert.NotNull(outcome.Problem);
        Assert.Equal(3, Left("a"));
    }
}
