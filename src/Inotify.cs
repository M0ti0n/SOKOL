using System.Runtime.InteropServices;
using System.Text;

namespace Sokol;

/// <summary>
/// Watches the folders of one list on Linux. Linux watches every folder separately. Here a folder is watched from the moment it is read, just before that,
/// and a notice belongs to the folder itself, not to a path: so nothing should be lost when folders are made, moved and renamed quickly.
/// (With FileSystemWatcher of .NET 10 a folder was now and then not watched any more after quick moving and renaming: test_random_work failed in 2 of 70 runs, with this in none of 69.)
/// </summary>
sealed unsafe partial class Inotify : IDisposable
{
    const uint Modify = 2, Attrib = 4, MovedFrom = 0x40, MovedTo = 0x80, Create = 0x100, Delete = 0x200, Unmount = 0x2000, Overflow = 0x4000, Ignored = 0x8000;
    const uint What = Modify | Attrib | MovedFrom | MovedTo | Create | Delete | 0x0700_0000;       // only folders, no links, nothing about files that are deleted but still open
    const uint IsDir = 0x4000_0000;

    readonly Lock gate = new();
    readonly Dictionary<int, Node> nodes = [];
    readonly Action<string, bool> tell;                        // where to look, and whether also below it
    readonly Action<bool> lost;                                // true: too many notices at once; false: the disk is gone
    readonly int fd;
    volatile bool end;

    /// <summary>Linux does not let us watch (all) the folders: there is a limit for each user.</summary>
    public volatile bool Few;

    public Inotify(Action<string, bool> tell, Action<bool> lost)
    {
        (this.tell, this.lost) = (tell, lost);
        fd = inotify_init1(0x80000);
        if (fd < 0) { Few = true; return; }
        new Thread(Read) { IsBackground = true, Name = "inotify" }.Start();
    }

    /// <summary>To be called before the folder is read. The same folder at another place on the list: from now on its notices belong there.</summary>
    public void Add(string path, Node dir)
    {
        if (fd < 0) return;
        lock (gate)
        {
            if (end) return;
            int w = inotify_add_watch(fd, path, What);
            if (w >= 0) nodes[w] = dir;
            else if (Marshal.GetLastPInvokeError() is 28 or 12) Few = true;       // everything else (gone, no right) shows when it is read
        }
    }

    void Read()
    {
        const int size = 256 * 1024;
        byte* b = (byte*)NativeMemory.Alloc(size);
        try
        {
            while (!end)
            {
                var p = new Poll { Fd = fd, Events = 1 };
                if (poll(&p, 1, 1000) <= 0 || end) continue;
                nint n = read(fd, b, size);
                if (n <= 0) continue;
                for (nint i = 0; i + 16 <= n;)
                {
                    int w = *(int*)(b + i);
                    uint mask = *(uint*)(b + i + 4);
                    int length = *(int*)(b + i + 12);
                    byte* name = b + i + 16;
                    i += 16 + length;
                    if ((mask & Overflow) != 0) { lost(true); continue; }
                    string? rel = null;
                    lock (gate)
                    {
                        if (!nodes.TryGetValue(w, out var dir)) continue;
                        if ((mask & Ignored) != 0) { nodes.Remove(w); continue; }          // deleted, or we ended it ourselves
                        if ((mask & Unmount) == 0)
                        {
                            // Moved out of the chosen folder, or not yet found at its new place. There it is watched again before it is read.
                            if (!dir.Live) { nodes.Remove(w); inotify_rm_watch(fd, w); continue; }
                            if (length == 0) continue;                                    // about the folder itself; the one above it says it too
                            rel = dir.Of(Encoding.UTF8.GetString(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(name)));
                        }
                    }
                    if (rel == null) lost(false);
                    else tell(rel, (mask & (Create | Delete | MovedFrom | MovedTo | IsDir)) != 0);      // new rights on a folder: maybe now it can be read
                }
            }
        }
        finally { NativeMemory.Free(b); close(fd); }
    }

    public void Dispose() { lock (gate) end = true; }

    [StructLayout(LayoutKind.Sequential)]
    struct Poll { public int Fd; public short Events, Got; }

    [LibraryImport("libc", SetLastError = true)]
    private static partial int inotify_init1(int flags);
    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int inotify_add_watch(int fd, string path, uint mask);
    [LibraryImport("libc")]
    private static partial int inotify_rm_watch(int fd, int w);
    [LibraryImport("libc")]
    private static partial int poll(Poll* p, nuint n, int ms);
    [LibraryImport("libc")]
    private static partial nint read(int fd, void* to, nuint size);
    [LibraryImport("libc")]
    private static partial int close(int fd);
}
