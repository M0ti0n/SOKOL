using System.Diagnostics;

namespace Sokol;

/// <summary>A folder on the list, with its folders and its drawings.</summary>
sealed class Node(string name, Node? up, bool inside)
{
    public readonly string Name = name;
    public readonly Node? Up = up;
    public readonly bool Inside = inside;                 // in a folder such as RISBE, at any depth
    public Dictionary<string, Node>? Kids;
    public Dictionary<string, FileRec>? Files;
    public bool Unread, Gone;

    /// <summary>The path from the chosen folder, with "/". Stays right for a node that was taken off the list.</summary>
    public string Rel => Up == null ? "" : Up.Up == null ? Name : Up.Rel + "/" + Name;
    string? kept;
    public string RelForSort => kept ??= Rel;                 // comparing many paths: made only once, and only when somebody sorts by folder
    public string Of(string file) => Up == null ? file : Rel + "/" + file;
    public bool Live { get { for (var n = this; n != null; n = n.Up) if (n.Gone) return false; return true; } }
}

readonly record struct FileRec(string Name, long Size, long Time);

enum Op : byte { Put, Del, DelDir }

readonly record struct Change(Op Op, Node Dir, FileRec File);

/// <summary>The disk or the folder is away (or suddenly empty). Nothing counts as deleted then.</summary>
sealed class AwayException(string why) : Exception(why);

/// <summary>
/// The live list of one chosen folder. A notice from the system only says WHERE to look: after a short silence that place is compared with the disk.
/// So it does not matter in which order the notices come, whether one is missing, or what exactly a program did while saving.
/// One thread owns the list; the sender only reads it, under <see cref="Gate"/>.
/// </summary>
sealed class Folder
{
    const int MostPending = 100_000, MostDirty = 200_000;
    static readonly long Settle = Quick.Ms(2000), Longest = Quick.Ms(15000);
    static readonly SemaphoreSlim OneBigScan = new(1, 1);      // several folders do not go through the disk at the same time

    public readonly string Name, Path;
    readonly string raw;
    readonly HashSet<string> insideNames;
    readonly TimeOnly night;
    readonly bool all;                                         // for the search: all files. SOVA still gets only the drawings

    public readonly Lock Gate = new();
    Node root;
    readonly Queue<Change> pending = new();
    public int Count { get; private set; }                     // files on the list
    public int Drawings { get; private set; }                  // those that SOVA gets
    public long Version { get; private set; }                  // goes up with every change of the list
    public int Dirs { get; private set; }
    public int Unread { get; private set; }
    public bool Full { get; private set; } = true;             // the whole list has to be sent
    public volatile bool Listed;

    struct Dirt { public long First, Last; public bool Deep; }
    readonly Lock dirtGate = new();
    readonly Dictionary<string, Dirt> dirty = new(Rules.Names);
    readonly AutoResetEvent wake = new(false);
    volatile bool broken, overflowed;
    volatile bool few;                                         // Linux does not let us watch all the folders: then the disk is looked at every ten minutes
    int buffer = 1 << 20;
    (ulong, ulong)? mark;
    long nextMark;

    public DateTime? LastChange, LastNight;
    public int NightDifferences;
    public double FirstSeconds;
    public readonly Trouble Trouble;
    public string Access = "wait";                             // wait, ok, denied, away: setup reads it from the status

    public Folder(Root r, Settings s)
    {
        (Name, Path) = (r.Name, r.Path);
        raw = Disk.Raw(Path);
        insideNames = new(s.Inside, StringComparer.OrdinalIgnoreCase);
        night = s.Night;
        all = s.Port != 0;
        root = new Node("", null, Path.Split('\\', '/').Any(insideNames.Contains));
        Trouble = new($"Mapa »{Name}«");
    }

    // ---- what the sender uses -----------------------------------------------------------------------------------------

    public readonly record struct Item(Node Dir, FileRec File);

    /// <summary>The whole list at one moment. What changes after it is in the queue.</summary>
    public Item[] Snapshot()
    {
        lock (Gate)
        {
            pending.Clear();
            Full = false;
            var wanted = new Item[Drawings];
            int i = 0;
            var todo = new Stack<Node>([root]);
            while (todo.TryPop(out var n))
            {
                if (n.Files != null) foreach (var f in n.Files.Values) if (Rules.Wanted(f.Name, n.Inside)) wanted[i++] = new(n, f);
                if (n.Kids != null) foreach (var k in n.Kids.Values) todo.Push(k);
            }
            return wanted;
        }
    }

    public bool TryPeek(out Change c) => pending.TryPeek(out c);   // only while holding Gate
    public void Taken() => pending.Dequeue();
    public int Pending { get { lock (Gate) return pending.Count; } }
    public void NeedFull() { lock (Gate) { Full = true; pending.Clear(); } }

    /// <summary>Goes through the whole list, in memory. A word that is in the name of a folder counts for everything below it.</summary>
    public void Search(Query q, int number, Hits hits)
    {
        lock (Gate)
        {
            hits.Total += Count;
            hits.TotalDirs += Dirs - 1;
            hits.Version += Version;
            hits.Listing |= !Listed;
            var todo = new Stack<(Node, uint)>([(root, 0u)]);
            while (todo.TryPop(out var x))
            {
                var (dir, above) = x;
                if (dir.Files != null && q.Kind != Kind.Folder)
                    foreach (var f in dir.Files.Values)
                        if (Kinds.Is(f.Name, q.Kind) && q.Match(f.Name, above, out int rank) is { } m && m == q.Full)
                        {
                            if (q.Hides(f.Name)) hits.Hidden++; else hits.Add(new(dir, f.Name, f.Size, f.Time, number, (byte)rank, false));
                        }
                if (dir.Kids == null) continue;
                foreach (var k in dir.Kids.Values)
                {
                    if (q.Match(k.Name, above, out int rank) is not { } m) continue;       // left out with "!", and everything below it too
                    if (m == q.Full && (q.Kind == Kind.Folder || q.Kind == Kind.Any && !q.Empty)) hits.Add(new(k, k.Name, 0, 0, number, (byte)rank, true));
                    todo.Push((k, m));
                }
            }
        }
    }

    // ---- changing the list --------------------------------------------------------------------------------------------

    bool OnList(Node dir, string file) => all || Rules.Wanted(file, dir.Inside);

    void Changed() { Version++; if (Listed) LastChange = DateTime.UtcNow; }

    /// <summary>For SOVA.</summary>
    void Tell(Op op, Node dir, FileRec f = default)
    {
        if (Full) return;                                      // the whole list goes anyway
        pending.Enqueue(new(op, dir, f));
        if (pending.Count <= MostPending) return;
        pending.Clear();
        Full = true;
    }

    bool Put(Node dir, Entry e)
    {
        var rec = new FileRec(e.Name, e.Size, e.Time);
        lock (Gate)
        {
            dir.Files ??= new(Rules.Names);
            if (dir.Files.TryGetValue(e.Name, out var old))
            {
                if (old == rec) return false;
                if (old.Name != rec.Name) DropFile(dir, e.Name);     // only big and small letters differ: for SOVA it is another name
            }
            bool wanted = Rules.Wanted(e.Name, dir.Inside);
            if (!dir.Files.ContainsKey(e.Name)) { Count++; if (wanted) Drawings++; }
            dir.Files.Remove(e.Name);
            dir.Files[e.Name] = rec;
            Changed();
            if (wanted) Tell(Op.Put, dir, rec);
            return true;
        }
    }

    bool DropFile(Node dir, string name)
    {
        lock (Gate)
        {
            if (dir.Files == null || !dir.Files.Remove(name, out var old)) return false;
            Count--;
            Changed();
            if (Rules.Wanted(old.Name, dir.Inside)) { Drawings--; Tell(Op.Del, dir, old); }
            return true;
        }
    }

    /// <summary>Takes a folder off the list, with everything below it. Returns the number of files.</summary>
    int DropDir(Node dir)
    {
        lock (Gate)
        {
            int files = 0, drawings = 0;
            var todo = new Stack<Node>([dir]);
            while (todo.TryPop(out var n))
            {
                files += n.Files?.Count ?? 0;
                if (n.Files != null) foreach (var f in n.Files.Values) if (Rules.Wanted(f.Name, n.Inside)) drawings++;
                Dirs--;
                if (n.Unread) Unread--;
                if (n.Kids != null) foreach (var k in n.Kids.Values) todo.Push(k);
            }
            dir.Gone = true;
            dir.Up!.Kids!.Remove(dir.Name);
            Count -= files;
            Drawings -= drawings;
            Changed();
            if (drawings > 0) Tell(Op.DelDir, dir);
            return files;
        }
    }

    Node AddDir(Node up, string name)
    {
        lock (Gate)
        {
            var n = new Node(name, up, up.Inside || insideNames.Contains(name));
            (up.Kids ??= new(Rules.Names))[name] = n;
            Dirs++;
            Changed();
            return n;
        }
    }

    // ---- comparing with the disk --------------------------------------------------------------------------------------

    string Real(string rel) => rel.Length == 0 ? raw : System.IO.Path.Join(raw, OperatingSystem.IsWindows() ? rel.Replace('/', '\\') : rel);

    static bool OnList(Entry e) => !e.Hidden && !e.Link && !Rules.LeftOut(e.Name) && Rules.IsText(e.Name);

    void CheckMark()
    {
        var now = Disk.Mark(raw, out bool denied);
        if (now == null) throw new AwayException(denied ? DeniedText : GoneText);
        if (now != mark) throw new AwayException($"Mapa {Path} je zdaj druga mapa ali drug disk.");
        nextMark = Environment.TickCount64 + 1000;
    }

    /// <summary>Everything gone at once: more likely a disk that went away than somebody's work.</summary>
    void CheckNotEmpty()
    {
        try { if (!Disk.List(raw).Any(OnList)) throw new AwayException(EmptyText); }
        catch (UnauthorizedAccessException) { throw new AwayException(DeniedText); }
        catch (IOException) { throw new AwayException(GoneText); }
    }

    string GoneText => $"Mape {Path} ni. Preveri, ali je disk priključen in ali se mapa še tako imenuje.";
    string EmptyText => $"Mapa {Path} je prazna. To ne šteje kot izbrisane risbe. Preveri, ali je pravi disk priključen.";
    string BrokenText => $"{(OperatingSystem.IsWindows() ? "Windows" : "Linux")} je nehal sporočati spremembe v mapi {Path}. Seznam se sam preveri znova.";
    string DeniedText => $"SOKOL ne sme brati mape {Path}. Na strežniku zaženi ukaz, ki ga kaže stran z nastavitvami, ali »{(OperatingSystem.IsWindows() ? "" : "sudo ")}sokol allow« s to mapo.";
    string FewText => $"Linux ne dovoli spremljati toliko map, kot jih je v mapi {Path}. Seznam zato pregledam vsakih 10 minut. Mejo dvigne ukaz »sudo sokol setup«.";

    /// <summary>Makes one folder on the list the same as on the disk. New folders come to "found". Returns the number of differences.</summary>
    int CompareOne(Node dir, bool deep, Stack<Node> found, bool first)
    {
        string rel = dir.Rel;
        List<Entry> seen;
        try
        {
            seen = Disk.List(Real(rel));
        }
        catch (UnauthorizedAccessException) when (dir != root)
        {
            CheckMark();
            lock (Gate)
            {
                if (dir.Kids != null) foreach (var k in dir.Kids.Values.ToArray()) DropDir(k);
                if (dir.Files != null) foreach (var f in dir.Files.Keys.ToArray()) DropFile(dir, f);
                if (!dir.Unread) { dir.Unread = true; Unread++; }
            }
            return 0;
        }
        catch (UnauthorizedAccessException) { throw new AwayException(DeniedText); }
        catch (IOException) when (dir != root)
        {
            CheckMark();
            Note(rel, true);                                   // gone meanwhile, or a disk error: look again later, nothing is taken off
            return 0;
        }
        catch (IOException) { CheckMark(); throw; }

        seen.RemoveAll(static e => !OnList(e));
        if (dir == root && seen.Count == 0 && Count > 0) throw new AwayException(EmptyText);
        if (dir.Unread) lock (Gate) { dir.Unread = false; Unread--; }

        int n = 0;
        var names = new HashSet<string>(seen.Count, StringComparer.Ordinal);
        foreach (var e in seen)
        {
            if (!e.IsDir && !OnList(dir, e.Name)) continue;
            names.Add(e.Name);
            if (!first && IsDirty(dir.Of(e.Name)) && !(e.IsDir && dir.Kids?.ContainsKey(e.Name) == true)) continue;   // it has its own turn soon
            if (e.IsDir)
            {
                if (dir.Kids != null && dir.Kids.TryGetValue(e.Name, out var kid))
                {
                    if (kid.Name == e.Name) { if (deep) found.Push(kid); continue; }
                    n += DropDir(kid);
                }
                if (DropFile(dir, e.Name)) n++;
                found.Push(AddDir(dir, e.Name));
            }
            else
            {
                if (dir.Kids != null && dir.Kids.TryGetValue(e.Name, out var kid)) n += DropDir(kid);
                if (Put(dir, e)) n++;
            }
        }
        // What is missing is not taken off at once: it may be in the middle of saving. It is looked at again after the usual silence.
        if (dir.Files != null) foreach (var f in dir.Files.Values) if (!names.Contains(f.Name) && Note(dir.Of(f.Name), true)) n++;
        if (dir.Kids != null) foreach (var k in dir.Kids.Values) if (!names.Contains(k.Name) && Note(k.Rel, true)) n++;
        return n;
    }

    /// <summary>Compares a folder and everything below it. "big": the first list and the nightly check, which give way to everything else on the server.</summary>
    int Compare(Node from, bool first = false, bool big = false)
    {
        int n = 0;
        var todo = new Stack<Node>([from]);
        if (big) { OneBigScan.Wait(App.Stopping); Disk.Background(true); }
        try
        {
            while (todo.TryPop(out var dir))
            {
                App.Stopping.ThrowIfCancellationRequested();
                if (broken) { CheckMark(); throw new AwayException(BrokenText); }
                if (Environment.TickCount64 >= nextMark) CheckMark();
                if (!dir.Live) continue;
                n += CompareOne(dir, true, todo, first);
                if (big && !first) WorkOff(nested: true);      // changes do not wait for the end of the nightly check
            }
        }
        finally
        {
            if (big) { Disk.Background(false); OneBigScan.Release(); }
        }
        return n;
    }

    /// <summary>Compares one place with the disk. "deep": also everything below it.</summary>
    void Look(string rel, bool deep, bool settled)
    {
        var parts = rel.Split('/');
        var dir = root;
        string at = "";
        for (int i = 0; ; i++)
        {
            if (dir.Unread) return;                            // the nightly check tries again
            bool last = i == parts.Length - 1;
            string part = parts[i];
            Node? kid = null;
            if (!last && dir.Kids != null && dir.Kids.TryGetValue(part, out kid)) { dir = kid; at = dir.Rel; continue; }

            string here = at.Length == 0 ? part : at + "/" + part;
            Entry? e;
            try { e = Disk.Probe(Real(here)); }
            catch (UnauthorizedAccessException) { Compare(dir); return; }
            catch (IOException) { CheckMark(); Note(rel, deep, later: true); return; }

            if (e == null || !OnList(e.Value))
            {
                CheckMark();                                   // before anything is taken off: is the disk still there?
                bool known = dir.Files?.ContainsKey(part) == true || dir.Kids?.ContainsKey(part) == true;
                if (e == null && !known && part.Contains('~')) // a short name (NAROCI~1) of something that is gone: compare the folder it was in
                {
                    var found = new Stack<Node>();
                    CompareOne(dir, false, found, false);
                    foreach (var f in found) Compare(f);
                    return;
                }
                if (!known) return;
                if (!settled) { Note(rel, deep); return; }     // still being worked on: missing now does not mean deleted
                DropFile(dir, part);
                if (dir.Kids != null && dir.Kids.TryGetValue(part, out kid)) DropDir(kid);
                return;
            }

            var x = e.Value;                                   // from here on its full name counts
            if (dir.Kids != null) dir.Kids.TryGetValue(x.Name, out kid);
            if (!x.IsDir)
            {
                if (!last) return;
                if (kid != null) DropDir(kid);
                if (OnList(dir, x.Name)) Put(dir, x); else DropFile(dir, x.Name);
                return;
            }
            if (kid != null && kid.Name == x.Name)
            {
                if (!last) { dir = kid; at = dir.Rel; continue; }
                if (deep) Compare(kid);
                return;
            }
            if (kid != null) DropDir(kid);
            DropFile(dir, x.Name);
            Compare(AddDir(dir, x.Name));                      // a new folder, also when the notice was for something below it
            return;
        }
    }

    // ---- notices ------------------------------------------------------------------------------------------------------

    /// <summary>Remembers a place to look at. Returns false when it was already known.</summary>
    bool Note(string rel, bool deep, bool later = false)
    {
        for (int i = 0, end; i < rel.Length; i = end + 1)
        {
            end = rel.IndexOf('/', i);
            if (end < 0) end = rel.Length;
            if (Rules.LeftOut(rel.AsSpan(i, end - i))) return false;
        }
        long now = Environment.TickCount64;
        lock (dirtGate)
        {
            if (dirty.Count >= MostDirty)
            {
                dirty.Clear();
                overflowed = true;
                (rel, deep) = ("", true);
            }
            bool known = dirty.TryGetValue(rel, out var d);
            if (!known) d.First = now;
            d.Last = later ? now + Quick.Ms(30000) : now;
            if (later) d.First = d.Last;
            d.Deep |= deep;
            dirty[rel] = d;
            if (dirty.Count == 1) wake.Set();
            return !known;
        }
    }

    bool IsDirty(string rel) { lock (dirtGate) return dirty.ContainsKey(rel); }

    FileSystemWatcher Watch()
    {
        var w = new FileSystemWatcher(Path)
        {
            IncludeSubdirectories = true,                      // all names: with a filter for *.dwg a renamed folder would go unnoticed
            InternalBufferSize = buffer,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.Attributes,
        };
        void Tell(string? name, bool deep) => Note(name == null ? "" : OperatingSystem.IsWindows() ? name.Replace('\\', '/') : name, deep || name == null);
        w.Created += (_, e) => Tell(e.Name, true);
        w.Deleted += (_, e) => Tell(e.Name, true);
        w.Changed += (_, e) => Tell(e.Name, false);
        w.Renamed += (_, e) => { Tell(e.OldName, true); Tell(e.Name, true); };
        w.Error += (_, e) =>
        {
            if (e.GetException() is InternalBufferOverflowException) { overflowed = true; Note("", true); }
            else if (!OperatingSystem.IsWindows() && e.GetException() is UnauthorizedAccessException) { }      // one folder below that we may not read; it is counted where the list is made
            else if (!OperatingSystem.IsWindows() && e.GetException() is IOException { HResult: 28 }) few = true;
            else
            {
                if (e.GetException() is System.ComponentModel.Win32Exception { NativeErrorCode: 87 }) buffer = 65536;   // this disk does not take the large one
                broken = true;                                 // otherwise the folder is away
                wake.Set();
            }
        };
        w.EnableRaisingEvents = true;
        return w;
    }

    /// <summary>Looks at the places that have been quiet long enough.</summary>
    void WorkOff(bool nested = false)
    {
        long now = Environment.TickCount64;
        List<(string, Dirt)>? due = null;
        lock (dirtGate)
        {
            if (dirty.Count == 0) return;
            foreach (var (rel, d) in dirty)
                if ((now >= d.Last + Settle || now >= d.First + Longest) && !(nested && rel.Length == 0)) (due ??= []).Add((rel, d));
            if (due == null) return;
        }
        CheckMark();
        if (Count > 0) CheckNotEmpty();
        if (overflowed) { overflowed = false; Log.Info($"Mapa »{Name}«: preveč sprememb naenkrat, pregledam vso mapo."); }
        foreach (var (rel, d) in due)
        {
            App.Stopping.ThrowIfCancellationRequested();
            bool settled;
            lock (dirtGate)
            {
                if (!dirty.TryGetValue(rel, out var fresh)) continue;
                settled = now >= fresh.Last + Settle;
                if (!settled && now < fresh.First + Longest) continue;
                dirty.Remove(rel);
            }
            if (rel.Length == 0) Compare(root); else Look(rel, d.Deep, settled);
        }
    }

    // ---- the work -----------------------------------------------------------------------------------------------------

    public void Run()
    {
        double wait = 5;
        while (!App.Stopping.IsCancellationRequested)
        {
            try
            {
                Once(ref wait);
            }
            catch (OperationCanceledException) { return; }
            catch (AwayException e) { Trouble.Say(e.Message); Access = e.Message == DeniedText ? "denied" : "away"; }
            catch (Exception e) { Trouble.Say($"Nepričakovana napaka: {e.GetType().Name}: {e.Message}"); }   // say it and go on: a service must not end
            App.Sleep(wait);
            wait = Math.Min(wait * 2, 60);
        }
    }

    /// <summary>From finding the folder to losing it.</summary>
    void Once(ref double wait)
    {
        mark = Disk.Mark(raw, out bool denied);
        if (mark == null) throw new AwayException(denied ? DeniedText : GoneText);
        CheckNotEmpty();

        lock (dirtGate) dirty.Clear();
        broken = overflowed = few = false;
        nextMark = 0;
        using var watcher = Watch();                           // first watch, then list: nothing can slip in between
        Access = "ok";
        var clock = Stopwatch.StartNew();
        if (!Listed)
        {
            // Begin from nothing: an earlier try may have ended in the middle.
            lock (Gate) { root = new Node("", null, root.Inside); pending.Clear(); Full = true; Count = Drawings = 0; Dirs = 1; Unread = 0; }
            Compare(root, first: true, big: true);
            CheckMark();
            FirstSeconds = clock.Elapsed.TotalSeconds;
            Listed = true;
            Log.Info($"Mapa »{Name}«: seznam je narejen. Datotek: {Count}, risb: {Drawings}, map: {Dirs}, čas: {FirstSeconds:0.0} s, map brez pravice za branje: {Unread}.");
        }
        else
        {
            int n = Compare(root);
            Log.Info($"Mapa »{Name}« je spet tu. Sprememb medtem: {n}.");
        }
        Trouble.Over();
        wait = 5;

        var nextNight = NextNight();
        long nextLook = Environment.TickCount64 + Quick.Ms(600_000);
        while (true)
        {
            if (few)
            {
                Trouble.Say(FewText);
                if (Environment.TickCount64 >= nextLook) { Compare(root, big: true); nextLook = Environment.TickCount64 + Quick.Ms(600_000); }
            }
            bool some;
            lock (dirtGate) some = dirty.Count > 0;
            WaitHandle.WaitAny([wake, App.Stopping.WaitHandle], some ? 100 : 1000);
            App.Stopping.ThrowIfCancellationRequested();
            if (broken) { CheckMark(); throw new AwayException(BrokenText); }
            if (Environment.TickCount64 >= nextMark) CheckMark();
            WorkOff();
            if (DateTime.Now < nextNight) continue;
            nextNight = NextNight();
            clock.Restart();
            NightDifferences = Compare(root, big: true);
            LastNight = DateTime.UtcNow;
            Log.Info($"Mapa »{Name}«: nočni pregled je končan. Razlik, ki jih {(OperatingSystem.IsWindows() ? "Windows" : "Linux")} ni sporočil: {NightDifferences}, čas: {clock.Elapsed.TotalSeconds:0.0} s.");
        }
    }

    DateTime NextNight()
    {
        var t = DateTime.Today + night.ToTimeSpan();
        return t > DateTime.Now ? t : t.AddDays(1);
    }

    /// <summary>For "sokol check": makes the list once, without watching and without sending.</summary>
    public Dictionary<string, int> CountOnce()
    {
        mark = Disk.Mark(raw, out bool denied);
        if (mark == null) throw new AwayException(denied ? DeniedText : GoneText);
        root = new Node("", null, root.Inside);
        Dirs = 1;
        Count = Drawings = 0;
        var clock = Stopwatch.StartNew();
        Compare(root, first: true, big: true);
        FirstSeconds = clock.Elapsed.TotalSeconds;
        return Snapshot().GroupBy(i => System.IO.Path.GetExtension(i.File.Name).ToLowerInvariant()).ToDictionary(g => g.Key, g => g.Count());
    }
}
