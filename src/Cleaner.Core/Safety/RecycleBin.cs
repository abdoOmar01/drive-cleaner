using System.ComponentModel;
using System.Runtime.InteropServices;
using Cleaner.Core.Native;

namespace Cleaner.Core.Safety;

public static class RecycleBin
{
    private const uint FOF_ALLOWUNDO = 0x40, FOF_NOCONFIRMATION = 0x10, FOF_WANTNUKEWARNING = 0x4000;
    private const uint FOFX_RECYCLEONDELETE = 0x80000;
    private const int COPYENGINE_E_USER_CANCELLED = unchecked((int)0x80270000);
    private const int ERROR_CANCELLED = unchecked((int)0x800704C7);

    public static (long Bytes, long Items) Query(string drive)
    {
        var info = new QueryInfo { Size = Marshal.SizeOf<QueryInfo>() };
        return SHQueryRecycleBinW(drive, ref info) == 0 ? (info.Bytes, info.Items) : (0, 0);
    }

    public static void Empty(string drive)
    {
        if (Query(drive).Items == 0) return;
        const uint noConfirmation = 1, noProgress = 2, noSound = 4;
        Marshal.ThrowExceptionForHR(SHEmptyRecycleBinW(IntPtr.Zero, drive, noConfirmation | noProgress | noSound));
    }

    /// <summary>
    /// Moves one item to the Recycle Bin. Windows shows its own progress, and warns before permanently
    /// deleting anything that does not fit in the bin.
    /// </summary>
    /// <returns>True if the item is gone from its place, false if the user stopped it.</returns>
    public static Task<bool> SendAsync(string path, PathGuard guard, IntPtr owner)
    {
        var done = new TaskCompletionSource<bool>();
        var thread = new Thread(() =>
        {
            try { done.SetResult(Send(path, guard, owner)); }
            catch (Exception e) { done.SetException(e); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); // required by the shell
        thread.Start();
        return done.Task;
    }

    private static bool Send(string path, PathGuard guard, IntPtr owner)
    {
        path = PathGuard.Normalize(path);
        // Check where it really is, in case a folder on the way is a link.
        string real;
        using (var handle = Win32.Open(path, Win32.FILE_READ_ATTRIBUTES, Win32.SHARE_ALL, Win32.FLAG_BACKUP_SEMANTICS | Win32.FLAG_OPEN_REPARSE_POINT))
            real = Win32.FinalPath(handle);
        foreach (var candidate in new[] { path, real })
            if (guard.CheckRecycle(candidate) is { Verdict: Verdict.Blocked or Verdict.InstalledProgram } no)
                throw new InvalidOperationException(no.Reason);

        var operation = (IFileOperation)new FileOperation();
        object? item = null;
        try
        {
            operation.SetOperationFlags(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING | FOFX_RECYCLEONDELETE);
            if (owner != IntPtr.Zero) operation.SetOwnerWindow(owner);
            var id = typeof(IShellItem).GUID;
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out item));
            operation.DeleteItem((IShellItem)item, IntPtr.Zero);
            int result = operation.PerformOperations();
            operation.GetAnyOperationsAborted(out bool aborted);
            if (aborted || result is COPYENGINE_E_USER_CANCELLED or ERROR_CANCELLED) return !Path.Exists(path);
            Marshal.ThrowExceptionForHR(result);
            return !Path.Exists(path);
        }
        finally
        {
            if (item is not null) Marshal.ReleaseComObject(item);
            Marshal.ReleaseComObject(operation);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueryInfo { public int Size; public long Bytes; public long Items; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string root, ref QueryInfo info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBinW(IntPtr window, string root, uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id,
        [MarshalAs(UnmanagedType.IUnknown)] out object item);

    [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")]
    private class FileOperation;

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem;

    // Every method up to the last one used must be listed, in this order.
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise(IntPtr sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr properties);
        void SetOwnerWindow(IntPtr window);
        void ApplyPropertiesToItem(IShellItem item);
        void ApplyPropertiesToItems(IntPtr items);
        void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr sink);
        void RenameItems(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] string name);
        void MoveItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, IntPtr sink);
        void MoveItems(IntPtr items, IShellItem folder);
        void CopyItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? name, IntPtr sink);
        void CopyItems(IntPtr items, IShellItem folder);
        void DeleteItem(IShellItem item, IntPtr sink);
        void DeleteItems(IntPtr items);
        void NewItem(IShellItem folder, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name,
            [MarshalAs(UnmanagedType.LPWStr)] string? template, IntPtr sink);
        [PreserveSig] int PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }
}
