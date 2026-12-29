using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Sokol;

/// <summary>
/// Answers searches: for the page in the browser, the window on the computers and other apps (docs/SEARCH.md), and for AI (MCP). Also the page itself and its settings (Page.cs, Admin.cs).
/// It gives only names, sizes and times; there is no request that opens, sends or changes a file.
/// </summary>
sealed class Web(int port)
{
    /// <summary>What goes back: a number, and maybe something with it.</summary>
    public readonly record struct Out(int Code, byte[]? Body = null, string Type = "application/json; charset=utf-8", string? Allow = null, bool Page = false);

    const int MostAtOnce = 32, MostEndings = 100;
    public const int MostOpen = 1000, MostBody = 65536, MostSeconds = 10;
    public const int MostItems = 1000;

    public readonly int Port = port;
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
            int https = Installation.Read()?.Https ?? 0;
            try
            {
                l.Prefixes.Add($"http://+:{Port}/");
                l.Start();
                if (https != 0)
                {
                    try { l.Prefixes.Add($"https://+:{https}/"); }
                    catch (HttpListenerException e) { Log.Problem($"https na vratih {https} ne dela: {e.Message} Popravi ga ukaz: sokol https"); }       // http goes on
                }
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
                    32 or 183 => $"Vrata {Port} že uporablja drug program. Drugo številko izbere ukaz, na primer: sokol setup {Port + 100}",
                    _ => $"Iskanje na vratih {Port} ne dela: {e.Message}",
                });
            }
            finally { listener = null; l.Close(); }
            App.Sleep(wait);
            wait = Math.Min(wait * 2, 300);
        }
    }

    public void Stop() { try { listener?.Abort(); } catch (ObjectDisposedException) { } }

    /// <summary>The same for both kinds of server. The page may load only what this server has, and nobody may put it into another page.</summary>
    public static IEnumerable<(string, string)> Headers(Out o)
    {
        yield return ("Cache-Control", o.Page && o.Type.StartsWith("font") ? "max-age=2592000" : o.Page ? "no-cache" : "no-store");
        yield return ("X-Content-Type-Options", "nosniff");
        if (o.Allow != null) yield return ("Allow", o.Allow);
        if (!o.Page) yield break;
        yield return ("Content-Security-Policy", "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; font-src 'self'; img-src 'self' data:; connect-src 'self'; form-action 'none'; base-uri 'none'; frame-ancestors 'none'");
        yield return ("Referrer-Policy", "no-referrer");
    }

    static Task End(HttpListenerContext c, int code) => End(c, new Out(code));

    static async Task End(HttpListenerContext c, Out o)
    {
        var body = o.Body;
        try
        {
            c.Response.StatusCode = o.Code;
            foreach (var (name, value) in Headers(o)) c.Response.Headers[name] = value;
            if (body?.Length > 0) c.Response.ContentType = o.Type;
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
            string path = r.Url?.AbsolutePath ?? "";
            if (Before(r.HttpMethod, path, n => r.Headers[n], r.IsSecureConnection) is { } done) { await End(c, done); return; }
            var body = await Read(r.InputStream, r.ContentLength64).WaitAsync(TimeSpan.FromSeconds(MostSeconds));
            if (body == null) { await End(c, 413); return; }
            await End(c, Work(path, n => r.Headers[n], body, r.RemoteEndPoint?.Address));
        }
        catch (TimeoutException) { try { c.Response.Abort(); } catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { } }
        catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException) { await End(c, 400); }
        catch (Exception e) { Log.Info($"Iskanje: nepričakovana napaka: {e.GetType().Name}: {e.Message}"); await End(c, 500); }
        finally { Interlocked.Decrement(ref open); }
    }

    /// <summary>
    /// What can be answered before the body is there. null: read it and go on with Work.
    /// Every request of a web page that asks for something has the header Origin. Only our own page may do that, so a page on the internet cannot ask through somebody's browser.
    /// The name must be one of this server too: otherwise that page could give its own name the address of this server and be "our own".
    /// </summary>
    public static Out? Before(string method, string path, Func<string, string?> headers, bool secure)
    {
        if (headers("Origin") is { } from && !(headers("Host") is { } host && Ours(host) && from.Equals((secure ? "https://" : "http://") + host, StringComparison.OrdinalIgnoreCase))) return new(403);
        if (Page.Get(path) is { } page) return method == "GET" ? page : new(405, Allow: "GET");
        if (path is not ("/api/search" or "/api/state" or "/api/admin" or "/mcp")) return new(404);
        return method == "POST" ? null : new(405, Allow: "POST");
    }

    static readonly string Domain = MyDomain();
    static string MyDomain() { try { return System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().DomainName; } catch (System.Net.NetworkInformation.NetworkInformationException) { return ""; } }

    /// <summary>A number, a name without dots, or the name of this server in its own domain or one that the internet does not have.</summary>
    static bool Ours(string host)
    {
        int cut = host.LastIndexOf(':');
        string name = (cut > host.LastIndexOf(']') ? host[..cut] : host).TrimEnd('.');
        if (IPAddress.TryParse(name, out _) || !name.Contains('.')) return true;
        int dot = name.IndexOf('.');
        string rest = name[(dot + 1)..].ToLowerInvariant();
        return name[..dot].Equals(Environment.MachineName.Split('.')[0], StringComparison.OrdinalIgnoreCase) && (rest.Equals(Domain, StringComparison.OrdinalIgnoreCase) || rest.Split('.')[^1] is "local" or "lan" or "home" or "internal" or "arpa" or "localdomain");
    }

    /// <summary>The answer to a request that has arrived whole. Only so many are at work at the same time.</summary>
    public Out Work(string path, Func<string, string?> headers, byte[] body, IPAddress? from)
    {
        try { return Interlocked.Increment(ref busy) <= MostAtOnce ? Answer(path, headers, body, from) : new(503); }
        finally { Interlocked.Decrement(ref busy); }
    }

    Out Answer(string path, Func<string, string?> headers, byte[] body, IPAddress? from)
    {
        if (path == "/mcp") { var (code, said) = new Mcp(headers).Answer(body); return new(code, said); }
        if (path == "/api/state") return new(200, State());
        try
        {
            using var d = JsonDocument.Parse(body);
            return path == "/api/admin" ? Admin.Answer(d.RootElement, headers("X-Sokol-Session"), from) : new(200, Search(d.RootElement));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or KeyNotFoundException) { return new(400, "{\"error\":\"bad request\"}"u8.ToArray()); }
    }

    /// <summary>A new choice of folders is a change too, whatever the numbers of the folders say.</summary>
    static long Mark(Shift s) => s.Turn * 1_000_000_000;

    /// <summary>null: too long</summary>
    public static async Task<byte[]?> Read(Stream s, long length)
    {
        var b = new byte[(length is >= 0 and <= MostBody ? length : MostBody) + 1];
        int n = await s.ReadAtLeastAsync(b, b.Length, false);
        return n > MostBody ? null : b[..n];
    }

    byte[] State()
    {
        var now = App.Now;
        long v = Mark(now);
        bool listing = false;
        foreach (var f in now.Folders) lock (f.Gate) { v += f.Version; listing |= !f.Listed; }
        return Encoding.UTF8.GetBytes($"{{\"change\":{v},\"listing\":{(listing ? "true" : "false")},\"version\":\"{App.Version}\"}}");
    }

    public static (Settings, List<Hit>, Hits) Find(string text, Kind kind, Order order, bool down, int limit, HashSet<string>? hide = null)
    {
        var now = App.Now;                                     // once: it can be another one a moment later
        var (settings, folders) = (now.Settings, now.Folders);
        var q = Query.Of(text, kind, settings.Roots);
        if (hide?.Count > 0) q.Hide = hide.GetAlternateLookup<ReadOnlySpan<char>>();
        var hits = new Hits(limit, order, down) { Version = Mark(now) };
        for (int i = 0; i < folders.Length; i++) folders[i].Search(q, i, hits);
        return (settings, hits.Sorted(), hits);
    }

    /// <summary>The whole path as other computers open it; empty when the setup does not know it.</summary>
    public static string Full(Settings settings, Hit h)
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
        var (settings, list, hits) = Find(Text("q"), kind, order, down, limit, Endings(j));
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
