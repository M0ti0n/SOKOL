using System.Text;
using System.Text.Json;

namespace Sokol;

/// <summary>For tests: SOKOL_QUICK=10 makes all waiting times ten times shorter. On a server it is never set.</summary>
static class Quick
{
    static readonly double By = double.TryParse(Environment.GetEnvironmentVariable("SOKOL_QUICK"), System.Globalization.CultureInfo.InvariantCulture, out double x) && x >= 1 ? x : 1;
    public static int Ms(double ms) => (int)(ms / By);
}

/// <summary>The folders that are on the list now, with what was chosen for them. A new choice makes a new one; a request keeps the one it began with.</summary>
sealed record Shift(Settings Settings, Folder[] Folders, Sender?[] Senders, long Turn, CancellationTokenSource End, List<Thread> Threads);

/// <summary>The running program: one thread for each folder, one for its sending, the page, and the status file.</summary>
static class App
{
    public const string Version = "0.4.0";
    static readonly CancellationTokenSource stop = new();
    static readonly List<Thread> threads = [];
    static readonly Lock changing = new();
    static volatile Shift now = new(new(), [], [], 0, new(), []);
    [ThreadStatic] static CancellationTokenSource? mine;       // of the shift that this thread works for
    static Web? web;
    static readonly DateTime started = DateTime.UtcNow;

    public static Shift Now => now;

    /// <summary>For a thread of a folder: when its shift ends. For all others: when the program ends.</summary>
    public static CancellationToken Stopping => (mine ?? stop).Token;

    /// <summary>Waits, but not when the program has to end.</summary>
    public static void Sleep(double seconds) => Stopping.WaitHandle.WaitOne(Quick.Ms(seconds * 1000));

    public static void Start(Settings s)
    {
        Directory.CreateDirectory(Places.Own);
        if (!File.Exists(Places.Settings) && File.Exists(Places.Installed) && File.Exists(Places.Old)) s.Save();     // from 0.3.0
        now = Begin(s, 1);
        if (s.Port != 0)
        {
            web = new Web(s.Port);
            Go("search", web.Run, threads);
        }
        Go("status", KeepStatus, threads);
    }

    static Shift Begin(Settings s, long turn)
    {
        string key = s.Url.Length > 0 ? s.PlainKey() : "";
        var end = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        Folder[] f = [.. s.Roots.Select(r => new Folder(r, s))];
        var shift = new Shift(s, f, [.. f.Select(x => s.Url.Length > 0 ? new Sender(x, s.Url, key) : null)], turn, end, []);
        for (int i = 0; i < f.Length; i++)
        {
            Go("folder " + f[i].Name, f[i].Run, shift.Threads, end);
            if (shift.Senders[i] is { } x) Go("sender " + f[i].Name, x.Run, shift.Threads, end);
        }
        return shift;
    }

    /// <summary>Changes the settings while everything is running. What does not matter for the lists changes at once; otherwise the lists are made again.</summary>
    public static void Change(Func<Settings, Settings> how)
    {
        lock (changing)
        {
            var old = now;
            var s = how(old.Settings.Copy());
            s.Port = old.Settings.Port;
            s.Save();
            var o = old.Settings;
            if (o.Url == s.Url && o.Key == s.Key && o.Night == s.Night && o.Inside.SequenceEqual(s.Inside) && o.Roots.Select(r => (r.Name, r.Path)).SequenceEqual(s.Roots.Select(r => (r.Name, r.Path)))) { now = old with { Settings = s }; return; }
            old.End.Cancel();
            long end = Environment.TickCount64 + 10_000;
            foreach (var t in old.Threads) t.Join((int)Math.Max(0, end - Environment.TickCount64));
            now = Begin(s, old.Turn + 1);
        }
    }

    static void Go(string name, Action work, List<Thread> list, CancellationTokenSource? shift = null)
    {
        var t = new Thread(() => { mine = shift; work(); }) { IsBackground = true, Name = name };
        list.Add(t);
        t.Start();
    }

    /// <summary>Ends in a few seconds, also in the middle of a request or of a big folder.</summary>
    public static void Stop()
    {
        stop.Cancel();
        web?.Stop();
        long end = Environment.TickCount64 + 5000;
        foreach (var t in threads.Concat(now.Threads)) t.Join((int)Math.Max(0, end - Environment.TickCount64));
    }

    static void KeepStatus()
    {
        string last = "";
        int age = 0;
        while (true)
        {
            string said = Status();
            if (said != last || ++age >= 15)
            {
                try { WriteFile(Places.Status, "{\"updated\":\"" + DateTime.UtcNow.ToString("O") + "\"," + said[1..]); (last, age) = (said, 0); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }     // somebody is reading it: next time
            }
            if (stop.Token.WaitHandle.WaitOne(2000)) return;
        }
    }

    /// <summary>Never half a file: first another one, then its name.</summary>
    public static void WriteFile(string path, string text)
    {
        File.WriteAllText(path + ".new", text, new UTF8Encoding(false));
        File.Move(path + ".new", path, true);
    }

    public static string Status()
    {
        var shift = now;
        using var m = new MemoryStream();
        using (var w = new Utf8JsonWriter(m, new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            void Time(string n, DateTime? t) { if (t != null) w.WriteString(n, t.Value.ToString("O")); else w.WriteNull(n); }
            void Bad(string n, Trouble t) { w.WriteStartObject(n); w.WriteString("now", t.Now); w.WriteString("last", t.Last); Time("at", t.At); w.WriteEndObject(); }
            w.WriteStartObject();
            w.WriteString("version", Version);
            w.WriteNumber("pid", Environment.ProcessId);
            Time("started", started);
            w.WriteNumber("port", web?.Port ?? 0);
            if (web != null) Bad("searchTrouble", web.Trouble);
            w.WriteBoolean("password", shift.Settings.Password.Length > 0);
            w.WriteStartArray("folders");
            for (int i = 0; i < shift.Folders.Length; i++)
            {
                var (f, s) = (shift.Folders[i], shift.Senders[i]);
                w.WriteStartObject();
                w.WriteString("name", f.Name);
                w.WriteString("path", f.Path);
                w.WriteString("access", f.Access);
                w.WriteBoolean("listed", f.Listed);
                w.WriteNumber("files", f.Count);
                w.WriteNumber("drawings", f.Drawings);
                w.WriteNumber("dirs", f.Dirs);
                w.WriteNumber("unread", f.Unread);
                w.WriteNumber("seconds", Math.Round(f.FirstSeconds, 1));
                w.WriteNumber("pending", f.Pending);
                Time("change", f.LastChange);
                Time("night", f.LastNight);
                w.WriteNumber("nightDifferences", f.NightDifferences);
                Bad("folderTrouble", f.Trouble);
                w.WriteBoolean("sova", s != null);
                if (s != null)
                {
                    Time("contact", s.Contact);
                    Time("sent", s.WholeSent);
                    Bad("sovaTrouble", s.Trouble);
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(m.ToArray());
    }
}

/// <summary>What is wrong now, and what was wrong last. The same problem is written down once, not every few minutes.</summary>
sealed class Trouble(string who)
{
    public string Now { get; private set; } = "";
    public string Last { get; private set; } = "";
    public DateTime? At { get; private set; }

    public void Say(string what)
    {
        if (what == Now) return;
        (Now, Last, At) = (what, what, DateTime.UtcNow);
        Log.Problem($"{who}: {what}");
    }

    public void Over()
    {
        if (Now.Length == 0) return;
        Now = "";
        Log.Info($"{who}: spet v redu.");
    }
}

/// <summary>The log files, and Windows' own log for what an administrator should notice.</summary>
static class Log
{
    const long Size = 5_000_000;
    const int Files = 10;
    static readonly Lock gate = new();
    public static bool Console, Events;

    public static void Info(string s) => Write("     ", s);
    public static void Problem(string s) { Write("NAPAKA", s); if (Events) EventLog.Write(2, s); }
    public static void Mile(string s) { Write("     ", s); if (Events) EventLog.Write(4, s); }

    static void Write(string kind, string s)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {kind,-6} {s.ReplaceLineEndings(" ")}";
        lock (gate)
        {
            if (Console) System.Console.WriteLine(line);
            try
            {
                string f = Places.Log(0);
                if (File.Exists(f) && new FileInfo(f).Length > Size)
                    for (int i = Files - 1; i > 0; i--) if (File.Exists(Places.Log(i - 1))) File.Move(Places.Log(i - 1), Places.Log(i), true);
                File.AppendAllText(f, line + Environment.NewLine);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }        // a full disk must not stop the program
        }
    }
}
