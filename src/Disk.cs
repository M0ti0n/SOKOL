using System.ComponentModel;
using System.IO.Enumeration;
using System.Runtime.InteropServices;

namespace Sraka;

/// <summary>One name in a folder, as the folder itself tells it. The file is never opened.</summary>
readonly record struct Entry(string Name, bool IsDir, bool Hidden, bool Link, long Size, long Time);

/// <summary>Everything that touches the disk. Only folders are opened, never files.</summary>
static unsafe partial class Disk
{
    static readonly EnumerationOptions All = new()
    {
        AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false, ReturnSpecialDirectories = false, BufferSize = 65536,
    };

    /// <summary>The form of a path that also works above 260 characters and takes names literally.</summary>
    public static string Raw(string path)
    {
        if (!OperatingSystem.IsWindows() || path.StartsWith(@"\\?\")) return path;
        return path.StartsWith(@"\\") ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }

    static long Seconds(DateTimeOffset t) => t.ToUnixTimeSeconds();

    static bool IsHidden(FileAttributes a) => (a & (FileAttributes.Hidden | FileAttributes.System)) != 0;

    /// <summary>All names in one folder. Throws when it cannot be read.</summary>
    public static List<Entry> List(string dir)
    {
        var found = new FileSystemEnumerable<(Entry, bool)>(dir, static (ref FileSystemEntry e) =>
        {
            bool isDir = e.IsDirectory;
            long time = 0;
            try { if (!isDir) time = Seconds(e.LastWriteTimeUtc); }
            catch (ArgumentOutOfRangeException) { }     // a damaged time must not stop the whole list
            return (new Entry(e.FileName.ToString(), isDir, IsHidden(e.Attributes), false, isDir ? 0 : e.Length, time),
                (e.Attributes & FileAttributes.ReparsePoint) != 0);
        }, All);
        var list = new List<Entry>();
        foreach (var (e, reparse) in found)
        {
            // Links have the attribute, but so do ordinary files in a volume with data deduplication. Only the tag tells them apart.
            if (reparse) { if (Probe(Path.Join(dir, e.Name)) is { } exact) list.Add(exact); }
            else list.Add(e);
        }
        return list;
    }

    /// <summary>One name, with its full and exact spelling (also when asked with a short name). null: it does not exist.</summary>
    public static Entry? Probe(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            FileSystemInfo i = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (!i.Exists && i.LinkTarget == null) return null;
            bool d = i is DirectoryInfo;
            return new Entry(i.Name, d, i.Name[0] == '.', i.LinkTarget != null, d ? 0 : ((FileInfo)i).Length, d ? 0 : Seconds(i.LastWriteTimeUtc));
        }
        FindData f;
        nint h = FindFirstFileExW(path, 1, &f, 0, 0, 0);
        if (h == -1)
        {
            int e = Marshal.GetLastPInvokeError();
            if (e is 2 or 3) return null;       // no such file, no such folder
            if (e == 5) throw new UnauthorizedAccessException();
            throw new IOException(new Win32Exception(e).Message, e);
        }
        FindClose(h);
        var a = (FileAttributes)f.Attributes;
        bool dir = (a & FileAttributes.Directory) != 0;
        // "Name surrogate": the tag of symbolic links, junctions and mounted disks, which lead somewhere else.
        bool link = (a & FileAttributes.ReparsePoint) != 0 && (f.Tag & 0x20000000) != 0;
        long time = ((long)f.WriteHigh << 32 | f.WriteLow) / 10_000_000 - 11_644_473_600;
        if (time is < -11_644_473_600 or > 253_402_300_799) time = 0;
        return new Entry(new string(f.Name), dir, IsHidden(a), link, dir ? 0 : (long)f.SizeHigh << 32 | f.SizeLow, dir ? 0 : time);
    }

    /// <summary>Which disk and folder this is. Another disk at the same place, or a new folder with the same name, has another mark. null: it is not there.</summary>
    public static (ulong, ulong)? Mark(string path, out bool denied)
    {
        denied = false;
        if (!OperatingSystem.IsWindows()) return Directory.Exists(path) ? (1, 1) : null;
        nint h = CreateFileW(path, 0x80, 7, 0, 3, 0x02000000, 0);   // only the attributes, share everything, a folder
        if (h == -1) { denied = Marshal.GetLastPInvokeError() == 5; return null; }
        HandleInfo i;
        bool ok = GetFileInformationByHandle(h, &i);
        CloseHandle(h);
        return ok && (i.Attributes & 0x10) != 0 ? (i.Volume, (ulong)i.IndexHigh << 32 | i.IndexLow) : null;
    }

    /// <summary>Lets everything else on the server go first: processor, disk and memory.</summary>
    public static void Background(bool on)
    {
        if (OperatingSystem.IsWindows()) SetThreadPriority(GetCurrentThread(), on ? 0x10000 : 0x20000);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct FindData
    {
        public uint Attributes;
        public ulong Created, Accessed;
        public uint WriteLow, WriteHigh, SizeHigh, SizeLow, Tag, Reserved;
        public fixed char Name[260];
        public fixed char Short[14];
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct HandleInfo
    {
        public uint Attributes;
        public ulong Created, Accessed, Written;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [LibraryImport("kernel32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindFirstFileExW(string path, int level, FindData* data, int search, nint filter, uint flags);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FindClose(nint h);

    [LibraryImport("kernel32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateFileW(string path, uint access, uint share, nint security, uint how, uint flags, nint template);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(nint h, HandleInfo* info);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint h);

    [LibraryImport("kernel32")]
    private static partial nint GetCurrentThread();

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetThreadPriority(nint thread, int priority);
}
