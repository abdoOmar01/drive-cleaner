using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Cleaner.Core.Engine;

namespace Cleaner.App.Services;

/// <summary>Keeps two copies from cleaning at once. A second start shows the first one's window and exits.</summary>
internal sealed partial class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _show;
    private readonly bool _owned;

    public SingleInstance()
    {
        // Copies with their own data folder (tests) do not affect the real one.
        string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AppPaths.Root.ToUpperInvariant())))[..16];
        _show = new(false, EventResetMode.AutoReset, @"Local\DriveCleaner.Show." + id);
        _mutex = new(true, @"Local\DriveCleaner." + id, out _owned);
    }

    public bool IsFirst => _owned;

    public void ShowFirst()
    {
        const uint anyProcess = unchecked((uint)-1);
        AllowSetForegroundWindow(anyProcess);
        _show.Set();
    }

    public void OnShow(Action action) =>
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => action(), null, Timeout.Infinite, executeOnlyOnce: false);

    public void Dispose()
    {
        if (_owned) _mutex.ReleaseMutex();
        _mutex.Dispose();
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);
}
