using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using Cleaner.Core.Engine;

namespace Cleaner.App.Elevation;

/// <summary>One line from the helper to the app.</summary>
internal sealed record HelperMessage(string Kind, string? A = null, string? B = null, string? C = null,
    CategoryResult? Result = null, CleanProgress? Progress = null);

/// <param name="Declined">The user said no to the administrator prompt, so nothing was done.</param>
/// <param name="Problem">Why the helper stopped before finishing. Results until then are still included.</param>
internal sealed record ElevatedOutcome(bool Declined, List<CategoryResult> Results, string? Problem = null);

/// <summary>
/// Starts a second copy of this app as administrator and follows its progress. The helper is given task
/// names only, never paths, so it cannot be told to delete anything outside the built-in list.
/// </summary>
internal static partial class ElevatedRunner
{
    public const string Switch = "--elevated-clean";
    public const string HibernationOn = "hibernation-on";
    private const int UserDeclined = 1223;

    /// <param name="launch">For testing: starts the helper for a pipe name and task list, and returns its process ID.</param>
    public static async Task<ElevatedOutcome> RunAsync(IReadOnlyCollection<string> tasks, ICleanLog log,
        IProgress<CleanProgress>? progress, CancellationToken cancel, Func<string, string, int>? launch = null)
    {
        string name = "DriveCleaner-" + Guid.NewGuid().ToString("N");
        await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance);

        var results = new List<CategoryResult>();
        int helper;
        try { helper = (launch ?? LaunchAsAdministrator)(name, string.Join(',', tasks)); }
        catch (Win32Exception e) when (e.NativeErrorCode == UserDeclined) { return new(true, results); }

        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
        {
            try { await pipe.WaitForConnectionAsync(timeout.Token); }
            catch (OperationCanceledException) { return new(false, results, "The administrator helper did not start."); }
            catch (IOException) { return new(false, results, "The administrator helper stopped unexpectedly."); }
        }
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out uint client) || client != helper)
            return new(false, results, "Something other than the administrator helper answered.");

        using var stop = cancel.Register(() =>
        {
            try { pipe.WriteByte((byte)'c'); }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { /* already finished */ }
        });

        using var reader = new StreamReader(pipe, leaveOpen: true);
        try
        {
            while (await reader.ReadLineAsync(CancellationToken.None) is { } line)
            {
                var message = JsonSerializer.Deserialize<HelperMessage>(line)!;
                switch (message.Kind)
                {
                    case "log": log.Write(message.A!, message.B!, message.C!); break;
                    case "progress": progress?.Report(message.Progress!); break;
                    case "result": results.Add(message.Result!); break;
                    case "error": return new(false, results, message.A);
                    case "done": return new(false, results);
                }
            }
        }
        catch (Exception e) when (e is IOException or JsonException) { /* cut off mid-line: reported below */ }
        return new(false, results, "The administrator helper stopped unexpectedly.");
    }

    private static int LaunchAsAdministrator(string pipe, string tasks)
    {
        using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [Switch, pipe, tasks])
            { UseShellExecute = true, Verb = "runas" })!;
        return process.Id;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientProcessId(IntPtr pipe, out uint processId);
}
