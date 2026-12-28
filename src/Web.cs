using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Sokol;

/// <summary>
/// Answers searches: for the window on the computers and for other apps (docs/SEARCH.md), and for AI (MCP).
/// It gives only names, sizes and times; there is no request that opens, sends or changes a file.
/// </summary>
sealed class Web(Settings settings, Folder[] folders)
{
    const int MostAtOnce = 32, MostEndings = 100;
    public const int MostOpen = 1000, MostBody = 65536, MostSeconds = 10;
    public const int MostItems = 1000;

    public readonly int Port = settings.Port;
    public readonly Trouble Trouble = new("Iskanje");
    volatile HttpListener? listener;
    int busy, open;                                            // at work now; begun and not yet finished

    public void Run()
    {
#if LINUX
        if (!OperatingSystem.IsWindows()) { LinuxWeb.Run(this); return; }
#endif
        double wait = 5;
        while (!App.Stopping.IsCancellationRequested)
        {
            var l = new HttpListener { IgnoreWriteExceptions = true };
            try
            {
                l.Prefixes.Add($"http://+:{Port}/");
                l.Start();
                if (OperatingSystem.IsWindows()) l.TimeoutManager.EntityBody = l.TimeoutManager.HeaderWait = l.TimeoutManager.IdleConnection = TimeSpan.FromSeconds(30);
                listener = l;
                Trouble.Over();
                Log.Info($"Iskanje odgovarja na vratih {Port}.");
                wait = 5;
                while (true)
                {
                    var c = l.GetContext();
                    if (Interlocked.Increment(ref open) > MostOpen) { Interlocked.Decrement(ref open); _ = End(c, 503); continue; }
                    ThreadPool.UnsafeQueueUserWorkItem(x => _ = Serve(x), c, false);
                }
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                if (App.Stopping.IsCancellationRequested) return;
                int code = (e as HttpListenerException)?.ErrorCode ?? 0;
                Trouble.Say(code switch
                {
                    5 => $"SOKOL nima dovoljenja za vrata {Port}. Zaženi »sokol setup«, ki to uredi.",
                    32 or 183 => $"Vrata {Port} že uporablja drug program. Zaženi »sokol setup« in izberi druga.",
                    _ => $"Iskanje na vratih {Port} ne dela: {e.Message}",
                });
            }
            finally { listener = null; l.Close(); }
            App.Sleep(wait);
            wait = Math.Min(wait * 2, 300);
        }
    }

    public void Stop() { try { listener?.Abort(); } catch (ObjectDisposedException) { } }

    static async Task End(HttpListenerContext c, int code, byte[]? body = null)
    {
        try
        {
            c.Response.StatusCode = code;
            c.Response.Headers["Cache-Control"] = "no-store";
            c.Response.Headers["X-Content-Type-Options"] = "nosniff";
            if (body?.Length > 0) c.Response.ContentType = "application/json; charset=utf-8";
            c.Response.ContentLength64 = body?.Length ?? 0;
            if (body?.Length > 0) await c.Response.OutputStream.WriteAsync(body);
            c.Response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException or IOException) { }     // the other side has gone
    }

    /// <summary>
    /// While a request is still coming in or an answer is going out, nothing waits for it: no thread, and it does not count as one of those that are at work.
    /// So other programs that send half a request and then nothing do not make the search slower for anybody.
    /// </summary>
    async Task Serve(HttpListenerContext c)
    {
        try
        {
            var r = c.Request;
            // Every request of a web page has this header, unless it only reads, and reading (GET) is refused. So a page on the internet cannot ask through somebody's browser.
            if (r.Headers["Origin"] != null) { await End(c, 403); return; }
            string path = r.Url?.AbsolutePath ?? "";
            if (!Known(path)) { await End(c, 404); return; }
            if (r.HttpMethod != "POST") { c.Response.Headers["Allow"] = "POST"; await End(c, 405); return; }
            var body = await Read(r.InputStream, r.ContentLength64).WaitAsync(TimeSpan.FromSeconds(MostSeconds));
            if (body == null) { await End(c, 413); return; }
            var (code, answer) = Work(path, n => r.Headers[n], body);
            await End(c, code, answer);
        }
        catch (TimeoutException) { try { c.Response.Abort(); } catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { } }
        catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException) { await End(c, 400); }
        catch (Exception e) { Log.Info($"Iskanje: nepričakovana napaka: {e.GetType().Name}: {e.Message}"); await End(c, 500); }
        finally { Interlocked.Decrement(ref open); }
    }

    public static bool Known(string path) => path is "/api/search" or "/api/state" or "/mcp";

    /// <summary>The answer to a request that has arrived whole. Only so many are at work at the same time.</summary>
    public (int, byte[]?) Work(string path, Func<string, string?> headers, byte[] body)
    {
        try { return Interlocked.Increment(ref busy) <= MostAtOnce ? Answer(path, headers, body) : (503, null); }
        finally { Interlocked.Decrement(ref busy); }
    }

    (int, byte[]) Answer(string path, Func<string, string?> headers, byte[] body)
    {
        if (path == "/mcp") return new Mcp(this, headers).Answer(body);
        if (path == "/api/state") return (200, State());
        try
        {
            using var d = JsonDocument.Parse(body);
            return (200, Search(d.RootElement));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return (400, "{\"error\":\"bad request\"}"u8.ToArray()); }
    }

    /// <summary>null: too long</summary>
    public static async Task<byte[]?> Read(Stream s, long length)
    {
        var b = new byte[(length is >= 0 and <= MostBody ? length : MostBody) + 1];
        int n = await s.ReadAtLeastAsync(b, b.Length, false);
        return n > MostBody ? null : b[..n];
    }

    byte[] State()
    {
        long v = 0;
        bool listing = false;
        foreach (var f in folders) lock (f.Gate) { v += f.Version; listing |= !f.Listed; }
        return Encoding.UTF8.GetBytes($"{{\"change\":{v},\"listing\":{(listing ? "true" : "false")},\"version\":\"{App.Version}\"}}");
    }

    public (List<Hit>, Hits) Find(string text, Kind kind, Order order, bool down, int limit, HashSet<string>? hide = null)
    {
        var q = Query.Of(text, kind, settings.Roots);
        if (hide?.Count > 0) q.Hide = hide.GetAlternateLookup<ReadOnlySpan<char>>();
        var hits = new Hits(limit, order, down);
        for (int i = 0; i < folders.Length; i++) folders[i].Search(q, i, hits);
        return (hits.Sorted(), hits);
    }

    public string NameOf(int folder) => settings.Roots[folder].Name;

    /// <summary>The whole path as other computers open it; empty when the setup does not know it.</summary>
    public string Full(Hit h)
    {
        string s = settings.Roots[h.Folder].Share;
        return s.Length == 0 ? "" : s.TrimEnd('\\') + "\\" + h.Path.Replace('/', '\\');
    }

    /// <summary>"bak" and ".bak" are the same.</summary>
    static HashSet<string>? Endings(JsonElement j)
    {
        if (!j.TryGetProperty("hide", out var l)) return null;
        if (l.GetArrayLength() > MostEndings) throw new FormatException();
        var s = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in l.EnumerateArray())
        {
            string e = (x.GetString() ?? "").TrimStart('.');
            if (e.Length is 0 or > 50) throw new FormatException();
            s.Add(e);
        }
        return s;
    }

    byte[] Search(JsonElement j)
    {
        string Text(string n) => j.TryGetProperty(n, out var v) ? v.GetString() ?? "" : "";
        var kind = Kinds.Parse(Text("kind")) ?? throw new FormatException();
        var order = Text("sort") switch { "" or "best" => Order.Best, "name" => Order.Name, "path" => Order.Path, "type" => Order.Type, "size" => Order.Size, "time" => Order.Time, _ => throw new FormatException() };
        bool down = j.TryGetProperty("desc", out var x) && x.GetBoolean();
        int limit = j.TryGetProperty("limit", out var y) ? Math.Clamp(y.GetInt32(), 1, MostItems) : 200;
        var clock = Stopwatch.StartNew();
        var (list, hits) = Find(Text("q"), kind, order, down, limit, Endings(j));
        using var m = new MemoryStream();
        using (var w = new Utf8JsonWriter(m, Sova.Json))
        {
            w.WriteStartObject();
            w.WriteNumber("found", hits.Found);
            w.WriteNumber("hidden", hits.Hidden);
            w.WriteNumber("files", hits.Total);
            w.WriteNumber("dirs", hits.TotalDirs);
            w.WriteNumber("change", hits.Version);
            w.WriteBoolean("listing", hits.Listing);
            w.WriteNumber("ms", Math.Round(clock.Elapsed.TotalMilliseconds, 1));
            w.WriteStartArray("folders");
            foreach (var r in settings.Roots) { w.WriteStartObject(); w.WriteString("name", r.Name); w.WriteString("share", r.Share); w.WriteEndObject(); }
            w.WriteEndArray();
            w.WriteStartArray("items");
            foreach (var h in list)
            {
                w.WriteStartObject();
                w.WriteNumber("f", h.Folder);
                w.WriteString("p", h.Path);
                if (h.IsDir) w.WriteBoolean("d", true);
                else { w.WriteNumber("s", h.Size); w.WriteString("t", Time(h.Time)); }
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return m.ToArray();
    }

    public static string Time(long t) => DateTimeOffset.FromUnixTimeSeconds(t).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
}
