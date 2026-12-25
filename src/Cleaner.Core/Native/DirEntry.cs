using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Cleaner.Core.Native;

/// <summary>One directory entry. <see cref="Size"/> is space used on disk, so online-only cloud files are 0.</summary>
internal readonly record struct DirEntry(
    string Name, FileAttributes Attributes, uint ReparseTag, long Size,
    long CreatedUtc, long WrittenUtc, long FileId)
{
    public bool IsDirectory => (Attributes & FileAttributes.Directory) != 0;

    /// <summary>A junction or symlink. Cloud placeholders are also reparse points but are not links.</summary>
    public bool IsLink => IsLinkTag(Attributes, ReparseTag);

    /// <summary>Later of created and modified: unpacked files keep an old modified time but get a new created time.</summary>
    public DateTime NewestUtc => DateTime.FromFileTimeUtc(Math.Max(0, Math.Max(CreatedUtc, WrittenUtc)));

    private const uint NameSurrogate = 0x20000000;

    public static bool IsLinkTag(FileAttributes attributes, uint tag) =>
        (attributes & FileAttributes.ReparsePoint) != 0 && (tag & NameSurrogate) != 0;
}

internal static class NativeDirectory
{
    private const int BufferSize = 64 * 1024;

    /// <summary>Opens a directory for listing only. Other programs are not blocked.</summary>
    public static SafeFileHandle OpenForScan(string path) =>
        Win32.Open(path, Win32.FILE_LIST_DIRECTORY | Win32.SYNCHRONIZE, Win32.SHARE_ALL, Win32.FLAG_BACKUP_SEMANTICS);

    public static List<DirEntry> Read(string path)
    {
        using var handle = OpenForScan(path);
        return Read(handle);
    }

    public static unsafe List<DirEntry> Read(SafeFileHandle handle)
    {
        var entries = new List<DirEntry>();
        void* buffer = NativeMemory.AlignedAlloc(BufferSize, 8);
        try
        {
            int infoClass = Win32.FileIdBothDirectoryRestartInfo;
            while (Win32.GetFileInformationByHandleEx(handle, infoClass, buffer, BufferSize))
            {
                infoClass = Win32.FileIdBothDirectoryInfo;
                byte* p = (byte*)buffer;
                while (true)
                {
                    // Field offsets of FILE_ID_BOTH_DIR_INFO.
                    var name = new string((char*)(p + 104), 0, *(int*)(p + 60) / sizeof(char));
                    if (name is not ("." or ".."))
                    {
                        var attributes = (FileAttributes)(*(uint*)(p + 56));
                        bool reparse = (attributes & FileAttributes.ReparsePoint) != 0;
                        entries.Add(new DirEntry(name, attributes, reparse ? *(uint*)(p + 64) : 0,
                            (attributes & FileAttributes.Directory) != 0 ? 0 : *(long*)(p + 48),
                            *(long*)(p + 8), *(long*)(p + 24), *(long*)(p + 96)));
                    }
                    uint next = *(uint*)p;
                    if (next == 0) break;
                    p += next;
                }
            }
            int error = Marshal.GetLastPInvokeError();
            if (error is not (Win32.ERROR_NO_MORE_FILES or Win32.ERROR_FILE_NOT_FOUND)) throw new Win32Exception(error);
            return entries;
        }
        finally { NativeMemory.AlignedFree(buffer); }
    }
}
