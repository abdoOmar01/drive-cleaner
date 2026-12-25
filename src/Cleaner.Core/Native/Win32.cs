using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Cleaner.Core.Native;

internal static class Win32
{
    public const uint FILE_LIST_DIRECTORY = 0x0001;
    public const uint FILE_READ_ATTRIBUTES = 0x0080;
    public const uint DELETE = 0x00010000;
    public const uint SYNCHRONIZE = 0x00100000;

    public const uint SHARE_NONE = 0;
    public const uint SHARE_READ_WRITE = 0x3;
    public const uint SHARE_ALL = 0x7;

    public const uint OPEN_EXISTING = 3;
    public const uint FLAG_BACKUP_SEMANTICS = 0x02000000;
    public const uint FLAG_OPEN_REPARSE_POINT = 0x00200000;

    public const int ERROR_FILE_NOT_FOUND = 2;
    public const int ERROR_PATH_NOT_FOUND = 3;
    public const int ERROR_ACCESS_DENIED = 5;
    public const int ERROR_NO_MORE_FILES = 18;
    public const int ERROR_SHARING_VIOLATION = 32;
    public const int ERROR_LOCK_VIOLATION = 33;
    public const int ERROR_USER_MAPPED_FILE = 1224;

    public const int FileAttributeTagInfo = 9;
    public const int FileIdBothDirectoryInfo = 10;
    public const int FileIdBothDirectoryRestartInfo = 11;
    public const int FileStandardInfo = 1;
    public const int FileDispositionInfoEx = 21;

    public const uint DISPOSITION_DELETE = 0x1;
    public const uint DISPOSITION_POSIX = 0x2;
    public const uint DISPOSITION_IGNORE_READONLY = 0x10;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    public static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern unsafe bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, void* buffer, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern unsafe bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, void* buffer, uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    public static extern unsafe uint GetFinalPathNameByHandleW(SafeFileHandle handle, char* buffer, uint length, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    public struct AttributeTag { public uint Attributes; public uint ReparseTag; }

    [StructLayout(LayoutKind.Sequential)]
    public struct StandardInfo
    {
        public long AllocationSize, EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending, Directory;
    }

    /// <summary>Adds the \\?\ prefix so long names and names ending in a dot or space work.</summary>
    public static string Extended(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) ? path : @"\\?\" + path;

    public static SafeFileHandle Open(string path, uint access, uint share, uint flags)
    {
        var handle = CreateFileW(Extended(path), access, share, IntPtr.Zero, OPEN_EXISTING, flags, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        int error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        throw new Win32Exception(error);
    }

    public static unsafe string FinalPath(SafeFileHandle handle)
    {
        uint size = 1024;
        while (true)
        {
            var buffer = new char[size];
            uint length;
            fixed (char* p = buffer) length = GetFinalPathNameByHandleW(handle, p, size, 0);
            if (length == 0) throw new Win32Exception();
            if (length >= size) { size = length + 1; continue; }
            var path = new string(buffer, 0, (int)length);
            return path.StartsWith(@"\\?\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)
                ? path[4..] : path;
        }
    }

    public static unsafe bool IsLink(SafeFileHandle handle)
    {
        AttributeTag info;
        if (!GetFileInformationByHandleEx(handle, FileAttributeTagInfo, &info, (uint)sizeof(AttributeTag)))
            throw new Win32Exception();
        return DirEntry.IsLinkTag((FileAttributes)info.Attributes, info.ReparseTag);
    }

    public static unsafe StandardInfo Standard(SafeFileHandle handle)
    {
        StandardInfo info;
        if (!GetFileInformationByHandleEx(handle, FileStandardInfo, &info, (uint)sizeof(StandardInfo)))
            throw new Win32Exception();
        return info;
    }

    public static unsafe void DeleteByHandle(SafeFileHandle handle)
    {
        uint flags = DISPOSITION_DELETE | DISPOSITION_POSIX | DISPOSITION_IGNORE_READONLY;
        if (!SetFileInformationByHandle(handle, FileDispositionInfoEx, &flags, sizeof(uint)))
            throw new Win32Exception();
    }
}
