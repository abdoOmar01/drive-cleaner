using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using Cleaner.Core.Engine;

namespace Cleaner.App.Elevation;

/// <summary>One line from the helper to the app.</summary>
internal sealed record HelperMessage(string Kind, string? A = null, string? B = null, string? C = null, CategoryResult? Result = null);

/// <summary>
/// Starts a second copy of this app as administrator and follows its progress. The helper is given task
/// names only, never paths, so it cannot be told to delete anything outside the built-in list.
/// </summary>
internal static partial class ElevatedRunner
{
    public const string Switch = "--elevated-clean";
    public const string HibernationOn = "hibernation-on";
    private const int UserDeclined = 1223;

    /// <returns>Results, or null if the user declined the administrator prompt.</returns>
    public static async Task<List<CategoryResult>?> RunAsync(IReadOnlyCollection<string> tasks, ICleanLog log, Action<string> progress, CancellationToken cancel)
    {
        string name = "CDriveCleaner-" + Guid.NewGuid().ToString("N");
        await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance);

        Process helper;
        try
        {
            helper = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [Switch, name, string.Join(',', tasks)])
                { UseShellExecute = true, Verb = "runas" })!;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == UserDeclined) { return null; }

        using (helper)
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
            {
                try { await pipe.WaitForConnectionAsync(timeout.Token); }
                catch (OperationCanceledException) { throw new IOException("The administrator helper did not start."); }
            }
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out uint client) || client != helper.Id)
                throw new IOException("Something other than the administrator helper answered.");

            using var stop = cancel.Register(() =>
            {
                try { pipe.WriteByte((byte)'c'); }
                catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { /* already finished */ }
            });

            var results = new List<CategoryResult>();
            bool finished = false;
            using var reader = new StreamReader(pipe, leaveOpen: true);
            while (await reader.ReadLineAsync(CancellationToken.None) is { } line)
            {
                var message = JsonSerializer.Deserialize<HelperMessage>(line)!;
                switch (message.Kind)
                {
                    case "log": log.Write(message.A!, message.B!, message.C!); break;
                    case "progress": progress(message.A!); break;
                    case "result": results.Add(message.Result!); break;
                    case "error": throw new InvalidOperationException(message.A);
                    case "done": finished = true; break;
                }
            }
            if (!finished) throw new IOException("The administrator helper stopped unexpectedly.");
            return results;
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientProcessId(IntPtr pipe, out uint processId);
}
