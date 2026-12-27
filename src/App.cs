using System.Text;
using System.Text.Json;

namespace Sokol;

/// <summary>For tests: SOKOL_QUICK=10 makes all waiting times ten times shorter. On a server it is never set.</summary>
static class Quick
{
    static readonly double By = double.TryParse(Environment.GetEnvironmentVariable("SOKOL_QUICK"), System.Globalization.CultureInfo.InvariantCulture, out double x) && x >= 1 ? x : 1;
    public static int Ms(double ms) => (int)(ms / By);
}

/// <summary>The running program: one thread for each folder, one for its sending, and the status file.</summary>
static class App
{
    public const string Version = "0.2.1";
    static readonly CancellationTokenSource stop = new();
    static readonly List<Thread> threads = [];
    static readonly List<(Folder F, Sender? S)> parts = [];
    static Web? web;
    static readonly DateTime started = DateTime.UtcNow;

    public static CancellationToken Stopping => stop.Token;

    /// <summary>Waits, but not when the program has to end.</summary>
    public static void Sleep(double seconds) => stop.Token.WaitHandle.WaitOne(Quick.Ms(seconds * 1000));

    public static void Start(Settings s, string key)
    {
        foreach (var r in s.Roots)
        {
            var f = new Folder(r, s);
            var x = s.Url.Length > 0 ? new Sender(f, s.Url, key) : null;
            parts.Add((f, x));
            Go("folder " + r.Name, f.Run);
            if (x != null) Go("sender " + r.Name, x.Run);
        }
        if (s.Port != 0)
        {
            web = new Web(s, [.. parts.Select(p => p.F)]);
            Go("search", web.Run);
        }
        Go("status", KeepStatus);
    }

    static void Go(string name, Action work)
    {
        var t = new Thread(() => work()) { IsBackground = true, Name = name };
        threads.Add(t);
        t.Start();
    }

    /// <summary>Ends in a few seconds, also in the middle of a request or of a big folder.</summary>
    public static void Stop()
    {
        stop.Cancel();
        web?.Stop();
        long end = Environment.TickCount64 + 5000;
        foreach (var t in threads) t.Join((int)Math.Max(0, end - Environment.TickCount64));
    }

    static void KeepStatus()
    {
        string last = "";
        int age = 0;
        while (true)
        {
            string now = Status();
            if (now != last || ++age >= 15)
            {
                try { WriteFile(Places.Status, "{\"updated\":\"" + DateTime.UtcNow.ToString("O") + "\"," + now[1..]); (last, age) = (now, 0); }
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

    static string Status()
    {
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
            w.WriteStartArray("folders");
            foreach (var (f, s) in parts)
            {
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
