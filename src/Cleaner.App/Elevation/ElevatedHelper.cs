using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using Cleaner.Core.Categories;
using Cleaner.Core.Engine;
using Cleaner.Core.Safety;
using Cleaner.Core.Tools;

namespace Cleaner.App.Elevation;

/// <summary>The administrator side. Shows no window, and exits when its work is done or the app goes away.</summary>
internal static class ElevatedHelper
{
    public static int Run(string pipeName, string[] tasks) => Run(pipeName, tasks, CategoryCatalog.ResolveElevated, PathGuard.Default);

    /// <summary>With the category list replaceable, so tests can use throwaway folders.</summary>
    internal static int Run(string pipeName, string[] tasks, Func<IEnumerable<string>, IReadOnlyList<Category>> resolve, PathGuard guard)
    {
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try { pipe.Connect(10_000); }
        catch (Exception e) when (e is TimeoutException or IOException) { return 2; }

        using var stop = new CancellationTokenSource();
        _ = WatchForStop(pipe, stop);
        // Not disposed: every line is already flushed, and disposing throws if the app has gone.
        var writer = new StreamWriter(pipe) { AutoFlush = true };
        var output = new PipeOutput(writer);
        try
        {
            bool hibernationOn = tasks.Contains(ElevatedRunner.HibernationOn);
            // Checks every name before doing any work.
            var categories = resolve(tasks.Where(t => t != ElevatedRunner.HibernationOn));
            if (hibernationOn) SystemTools.SetHibernation(true);

            var engine = new CleanEngine(guard, output);
            foreach (var category in categories)
            {
                if (stop.IsCancellationRequested) break;
                output.Send(new("result", Result: engine.Clean(category, p => output.Send(new("progress", Progress: p)), stop.Token)));
            }
            output.Send(new("done"));
            return 0;
        }
        catch (IOException) { return 2; } // the app has gone
        catch (Exception e)
        {
            try { output.Send(new("error", e.Message)); } catch (IOException) { }
            return 1;
        }
    }

    /// <summary>Any byte means the user pressed Stop. End of stream means the app closed.</summary>
    private static async Task WatchForStop(Stream pipe, CancellationTokenSource stop)
    {
        try { int _ = await pipe.ReadAsync(new byte[1]); stop.Cancel(); }
        catch (IOException) { stop.Cancel(); }
        catch (Exception e) when (e is ObjectDisposedException or OperationCanceledException) { /* the work is done */ }
    }

    private sealed class PipeOutput(StreamWriter writer) : ICleanLog
    {
        private readonly Lock _gate = new();
        public void Send(HelperMessage message) { lock (_gate) writer.WriteLine(JsonSerializer.Serialize(message)); }
        public void Write(string action, string item, string detail) => Send(new("log", action, item, detail));
    }
}
