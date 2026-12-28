using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;

namespace Sokol;

/// <summary>SOVA wants the whole list again.</summary>
sealed class NeedFullException : Exception;

/// <summary>What SOVA said to one request.</summary>
enum Reply { Taken, NeedFull, BadKey, BadRequest, Away }

/// <summary>Requests to SOVA. The key is only in the header here, and in no message.</summary>
sealed class Sova : IDisposable
{
    public readonly string Address;
    readonly HttpClient http;
    readonly Uri target;
    readonly AuthenticationHeaderValue key;

    public Sova(string address, string key)
    {
        Address = address;
        target = new Uri(address + "/api/files");
        this.key = new("Bearer", key);
        http = new(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,                         // the key goes to this address and to no other
            UseProxy = false, UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(10), PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        }) { Timeout = TimeSpan.FromMilliseconds(Quick.Ms(30_000)), MaxResponseContentBufferSize = 65536 };
    }

    public Reply Post(ReadOnlyMemory<byte> body, out string why)
    {
        why = "";
        try
        {
            using var r = new HttpRequestMessage(HttpMethod.Post, target) { Content = new ReadOnlyMemoryContent(body) };
            r.Headers.Authorization = key;
            r.Content.Headers.ContentType = new("application/json") { CharSet = "utf-8" };
            using var a = http.Send(r, HttpCompletionOption.ResponseContentRead, App.Stopping);
            int code = (int)a.StatusCode;
            switch (code)
            {
                case 200 when IsOk(a): return Reply.Taken;
                case 409: return Reply.NeedFull;
                case 401 or 403:
                    why = $"SOVA ne sprejme ključa ({code}). V SOVI naredi nov ključ in zaženi »sokol setup«.";
                    return Reply.BadKey;
                case 400 or 413:
                    why = $"SOVA je zavrnila sporočilo ({code}). To je napaka v SOKOLU: pošlji dnevnik tistemu, ki ga vzdržuje.";
                    return Reply.BadRequest;
                case 404 or 405:
                    why = $"SOVA na {Address} še ne pozna SOKOLA ({code}). Posodobi SOVO.";
                    return Reply.Away;
                case 429 or >= 500:
                    why = $"SOVA na {Address} odgovarja z napako {code}. Preveri, ali strežnik SOVE deluje.";
                    return Reply.Away;
                default:
                    why = $"Na {Address} odgovarja nekaj, kar ni SOVA ({code}). Preveri naslov in zaženi »sokol setup«.";
                    return Reply.Away;
            }
        }
        catch (OperationCanceledException) when (App.Stopping.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or ObjectDisposedException)      // the last: the connection went in the middle of the answer
        {
            why = Certificate(e)
                ? $"Potrdilo (certifikat) SOVE na {Address} ni zaupanja vredno. Namesti pravo potrdilo; SOKOL ga ne bo preskočil."
                : $"SOVA ne odgovarja na {Address}. Preveri, ali strežnik SOVE deluje.";
            return Reply.Away;
        }
    }

    static bool Certificate(Exception? e) { for (; e != null; e = e.InnerException) if (e is AuthenticationException) return true; return false; }

    static bool IsOk(HttpResponseMessage a)
    {
        try
        {
            using var s = a.Content.ReadAsStream();
            using var d = JsonDocument.Parse(s);
            return d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True;
        }
        catch (JsonException) { return false; }
    }

    public void Dispose() => http.Dispose();

    public static readonly JsonWriterOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void Head(Utf8JsonWriter w, string kind, string root, string run, long n)
    {
        w.WriteStartObject();
        w.WriteNumber("v", 1);
        w.WriteString("kind", kind);
        w.WriteString("root", root);
        w.WriteString("run", run);
        w.WriteNumber("n", n);
    }

    /// <summary>For the setup: a sign of life of a run that SOVA cannot know. "409" means that address, key and agreement are right. It changes nothing.</summary>
    public Reply Try(string root, out string why)
    {
        var b = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(b, Json))
        {
            Head(w, "hello", root, Guid.NewGuid().ToString("N"), 0);
            w.WriteNumber("count", 0);
            w.WriteString("version", App.Version);
            w.WriteEndObject();
        }
        return Post(b.WrittenMemory, out why);
    }
}

/// <summary>Sends the whole list of one folder and then its changes (docs/PROTOCOL.md).</summary>
sealed class Sender(Folder f, string url, string key)
{
    const int Body = 480_000;                                  // the agreement says at most 500 kB
    static readonly SemaphoreSlim One = new(1, 1);             // one request at a time, also with several folders

    readonly Sova sova = new(url, key);
    readonly ArrayBufferWriter<byte> body = new(Body + 20_000);
    string run = "";
    long n;                                                    // the number of the next request
    long badAt = -1;

    public DateTime? Contact, WholeSent;
    public readonly Trouble Trouble = new("SOVA");

    /// <summary>The same request until it is taken. SOVA does not apply it twice.</summary>
    void Post()
    {
        double wait = 5;
        while (true)
        {
            One.Wait(App.Stopping);
            Reply r;
            string why;
            try { r = sova.Post(body.WrittenMemory, out why); }
            finally { One.Release(); }
            if (r is Reply.Taken or Reply.NeedFull)
            {
                Contact = DateTime.UtcNow;
                Trouble.Over();
                if (r == Reply.Taken) return;
                throw new NeedFullException();
            }
            Trouble.Say(why);
            if (r == Reply.BadRequest)
            {
                // Once at once, and if that does not help, every hour.
                long now = Environment.TickCount64;
                Log.Info($"Zavrnjeno sporočilo: mapa »{f.Name}«, {body.WrittenCount} bajtov, začetek: {Encoding.UTF8.GetString(body.WrittenSpan[..Math.Min(110, body.WrittenCount)])}");
                if (badAt >= 0 && now - badAt < Quick.Ms(3_600_000)) App.Sleep(3600);
                badAt = Environment.TickCount64;
                App.Stopping.ThrowIfCancellationRequested();
                throw new NeedFullException();
            }
            App.Sleep(r == Reply.BadKey ? 300 : wait);
            App.Stopping.ThrowIfCancellationRequested();
            wait = Math.Min(wait * 2, 300);
        }
    }

    void Send(string kind, long? count = null, bool hello = false)
    {
        body.ResetWrittenCount();
        using (var w = new Utf8JsonWriter(body, Sova.Json))
        {
            Sova.Head(w, kind, f.Name, run, hello ? n - 1 : n);
            if (count != null) w.WriteNumber("count", count.Value);
            if (hello) w.WriteString("version", App.Version);
            w.WriteEndObject();
        }
        Post();
        if (!hello) n++;
    }

    /// <summary>Fills one request, but not over the limit. "next" gives one item after another; "size" is its largest size.</summary>
    void SendItems(string kind, string list, Func<(string Path, Op Op, FileRec File)?> peek, Action taken, Lock? gate)
    {
        body.ResetWrittenCount();
        using (var w = new Utf8JsonWriter(body, Sova.Json))
        {
            Sova.Head(w, kind, f.Name, run, n);
            w.WriteStartArray(list);
            gate?.Enter();
            try
            {
                while (peek() is var (path, op, file))
                {
                    if (w.BytesCommitted + w.BytesPending + Encoding.UTF8.GetByteCount(path) + 120 > Body && w.BytesCommitted + w.BytesPending > 200) break;
                    w.WriteStartObject();
                    if (kind == "changes") w.WriteString("op", op switch { Op.Put => "put", Op.Del => "del", _ => "deldir" });
                    w.WriteString("p", path);
                    if (op == Op.Put)
                    {
                        w.WriteNumber("s", file.Size);
                        w.WriteString("t", DateTimeOffset.FromUnixTimeSeconds(file.Time).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"));
                    }
                    w.WriteEndObject();
                    taken();
                }
            }
            finally { gate?.Exit(); }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        Post();
        n++;
    }

    void Whole()
    {
        (run, n) = (Guid.NewGuid().ToString("N"), 0);
        Send("start");
        var all = f.Snapshot();                                // only now: SOVA may have been away for days
        for (int i = 0; i < all.Length;)
            SendItems("part", "files", () => i < all.Length ? (all[i].Dir.Of(all[i].File.Name), Op.Put, all[i].File) : null, () => i++, null);
        Send("done", all.Length);
        WholeSent = DateTime.UtcNow;
        Log.Info($"Mapa »{f.Name}«: SOVA ima ves seznam, risb: {all.Length}.");
    }

    public void Run()
    {
        long hello = 0;
        double again = 0;                                      // how long to wait before the next whole list: never a storm
        while (!App.Stopping.IsCancellationRequested)
        {
            try
            {
                if (!f.Listed) { App.Sleep(0.5); continue; }
                if (f.Full)
                {
                    Whole();
                    hello = Environment.TickCount64;
                    GC.Collect(2, GCCollectionMode.Aggressive, true, true);     // the big lists are done with; give the memory back to the server
                    continue;
                }
                App.Sleep(1);
                int sent = 0;
                while (!f.Full && f.Pending > 0)
                {
                    SendItems("changes", "items",
                        () => !f.Full && f.TryPeek(out var c) ? (c.Op == Op.DelDir ? c.Dir.Rel : c.Dir.Of(c.File.Name), c.Op, c.File) : null,
                        () => { f.Taken(); sent++; }, f.Gate);
                    hello = Environment.TickCount64;
                    again = 0;
                }
                if (sent > 0) Log.Info($"Mapa »{f.Name}«: poslanih sprememb {sent}.");
                if (Environment.TickCount64 - hello < Quick.Ms(60_000)) continue;
                int count;
                lock (f.Gate) { if (f.Full || f.TryPeek(out _)) continue; count = f.Drawings; }
                Send("hello", count, hello: true);
                hello = Environment.TickCount64;
                again = 0;
            }
            catch (OperationCanceledException) { return; }
            catch (NeedFullException)
            {
                f.NeedFull();
                Log.Info($"Mapa »{f.Name}«: SOVA potrebuje ves seznam.");
                App.Sleep(again);
                again = Math.Min(again == 0 ? 5 : again * 2, 300);
            }
            catch (Exception e)
            {
                Trouble.Say($"Nepričakovana napaka: {e.GetType().Name}: {e.Message}");
                f.NeedFull();
                App.Sleep(30);
            }
        }
    }
}
