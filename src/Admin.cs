using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Sokol;

/// <summary>
/// The settings on the page (POST /api/admin, always {"do": ...}). Only with the password; the first one is chosen with the code that the setup shows on the server.
/// It can only choose among what the account of the service may see. It gives nobody a right on the server and starts no program that somebody typed.
/// </summary>
static class Admin
{
    const int Least = 6, MostWrong = 5, MostNames = 3000;
    static readonly TimeSpan Awake = TimeSpan.FromHours(12);
    static readonly Lock gate = new();
    static readonly Dictionary<string, DateTime> sessions = [];                         // the hash of the session: until when
    static readonly Dictionary<string, (int Wrong, long Until)> guests = [];            // who typed something wrong

    /// <summary>What the person did wrong, in his words.</summary>
    sealed class No(string what) : Exception(what);

    public static Web.Out Answer(JsonElement j, string? session, IPAddress? from)
    {
        string what = Text(j, "do"), who = from?.ToString() ?? "?";
        try
        {
            switch (what)
            {
                case "state":
                    return Json(w =>
                    {
                        w.WriteString("version", App.Version);
                        w.WriteBoolean("password", App.Now.Settings.Password.Length > 0);
                        w.WriteBoolean("in", Known(session));
                        w.WriteBoolean("ready", App.Now.Settings.Roots.Count > 0);
                        w.WriteString("reset", OperatingSystem.IsWindows() ? $"& \"{Places.Exe}\" password" : "sudo sokol password");
                    });
                case "enter": return Enter(j, who);
                case "begin": return Begin(j, who);
            }
            if (!Known(session)) return Say(401, "Prijava je potekla. Prijavi se znova.");
            switch (what)
            {
                case "leave": lock (gate) sessions.Remove(Hash(session!)); return Json(_ => { });
                case "get": return Json(All);
                case "browse": return Browse(Text(j, "path"));
                case "look": return Look(Text(j, "path"));
                case "sova": return Sova_(j);
                case "save": Save(j); Log.Info($"Nastavitve so shranjene (računalnik {who})."); return Json(All);
                case "password": return Change(j, who);
                default: return new(400, "{\"error\":\"bad request\"}"u8.ToArray());
            }
        }
        catch (No e) { return Say(422, e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            Log.Problem($"Nastavitev ni bilo mogoče shraniti: {e.Message}");
            return Say(500, "Strežnik nastavitev ne more shraniti: " + e.Message);
        }
    }

    static string Text(JsonElement j, string n) => j.TryGetProperty(n, out var v) ? v.GetString() ?? "" : "";

    static Web.Out Json(Action<Utf8JsonWriter> body, int code = 200)
    {
        using var m = new MemoryStream();
        using (var w = new Utf8JsonWriter(m, Sova.Json)) { w.WriteStartObject(); body(w); w.WriteEndObject(); }
        return new(code, m.ToArray());
    }

    static Web.Out Say(int code, string what) => Json(w => w.WriteString("error", what), code);

    // ---- who may ------------------------------------------------------------------------------------------------------

    static string Hash(string session) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(session)));

    static bool Known(string? session)
    {
        if (session is not { Length: > 0 and < 100 }) return false;
        string h = Hash(session);
        lock (gate)
        {
            if (!sessions.TryGetValue(h, out var until)) return false;
            if (until < DateTime.UtcNow) { sessions.Remove(h); return false; }
            sessions[h] = DateTime.UtcNow + Awake;
            return true;
        }
    }

    static Web.Out Welcome()
    {
        string s = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        lock (gate)
        {
            foreach (var old in sessions.Where(x => x.Value < DateTime.UtcNow).ToArray()) sessions.Remove(old.Key);
            sessions[Hash(s)] = DateTime.UtcNow + Awake;
        }
        return Json(w => w.WriteString("session", s));
    }

    /// <summary>After five wrong tries a minute of waiting, then after every one. One try at a time for everybody, so that nobody can keep the processor busy with it.</summary>
    static bool Try(string who, Func<bool> right)
    {
        lock (guests)
        {
            var (wrong, until) = guests.GetValueOrDefault(who);
            long now = Environment.TickCount64;
            if (until > now) throw new No($"Preveč napačnih poskusov. Počakaj {Math.Ceiling((until - now) / 1000.0):0} s in poskusi znova.");
            if (right()) { guests.Remove(who); return true; }
            if (guests.Count > 1000) guests.Clear();
            guests[who] = (wrong + 1, wrong + 1 >= MostWrong ? now + Quick.Ms(60_000) : 0);
            Log.Info($"Nastavitve: napačno geslo ali koda (računalnik {who}).");
            return false;
        }
    }

    static Web.Out Enter(JsonElement j, string who)
    {
        string p = Text(j, "password");
        if (App.Now.Settings.Password.Length == 0) throw new No("Geslo še ni izbrano.");
        if (p.Length > 200 || !Try(who, () => Guard.Fits(p, App.Now.Settings.Password))) throw new No("Geslo ni pravo.");
        return Welcome();
    }

    static string Good(string p)
    {
        if (p.Length < Least) throw new No($"Geslo naj ima vsaj {Least} znakov.");
        if (p.Length > 200 || p.Any(char.IsControl)) throw new No("Tega gesla ni mogoče uporabiti. Izberi drugo.");
        return Guard.Hash(p);
    }

    /// <summary>The first password, or a new one for somebody who forgot it. The code is good for one time.</summary>
    static Web.Out Begin(JsonElement j, string who)
    {
        string typed = Guard.Short(Text(j, "code")), p = Text(j, "password");
        bool Right() => Installation.Read() is { Code.Length: > 0 } i && i.Code != App.Now.Settings.Used && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(typed), Encoding.ASCII.GetBytes(i.Code));
        if (p.Length < Least) Good(p);                         // first this: a wrong password must not cost the code
        if (!Try(who, Right)) throw new No("Koda ni prava ali pa je že uporabljena. Novo pokaže ukaz na strežniku.");
        string kept = Good(p);
        App.Change(s => { (s.Password, s.Used) = (kept, typed); return s; });
        lock (gate) sessions.Clear();
        Log.Info($"Nastavitve: izbrano je novo geslo (računalnik {who}).");
        return Welcome();
    }

    static Web.Out Change(JsonElement j, string who)
    {
        string old = Text(j, "old"), p = Text(j, "password");
        if (old.Length > 200 || !Try(who, () => Guard.Fits(old, App.Now.Settings.Password))) throw new No("Staro geslo ni pravo.");
        string kept = Good(p);
        App.Change(s => { s.Password = kept; return s; });
        lock (gate) sessions.Clear();
        return Welcome();
    }

    // ---- what is chosen now -------------------------------------------------------------------------------------------

    static void All(Utf8JsonWriter w)
    {
        var s = App.Now.Settings;
        w.WriteBoolean("windows", OperatingSystem.IsWindows());
        w.WriteString("address", $"http://{Setup.Address()}:{s.Port}");
        var made = Installation.Read();
        w.WriteString("https", made is { Https: > 0 } ? $"https://{(made.Names.LastOrDefault(n => IPAddress.TryParse(n, out _)) ?? made.Names.FirstOrDefault() ?? Setup.Address())}:{made.Https}" : "");
        w.WriteString("httpsCommand", OperatingSystem.IsWindows() ? $"& \"{Places.Exe}\" https" : "sudo sokol https");
        w.WriteString("trust", Setup.Trust(s.Port));
        w.WriteString("url", s.Url);
        w.WriteBoolean("key", s.Key.Length > 0);
        w.WriteString("night", s.Night.ToString("HH:mm"));
        w.WriteStartArray("inside");
        foreach (string i in s.Inside) w.WriteStringValue(i);
        w.WriteEndArray();
        w.WriteStartArray("folders");
        foreach (var r in s.Roots) { w.WriteStartObject(); w.WriteString("name", r.Name); w.WriteString("path", r.Path); w.WriteString("share", r.Share); w.WriteString("command", Command(r.Path)); w.WriteEndObject(); }
        w.WriteEndArray();
        w.WritePropertyName("status");
        w.WriteRawValue(App.Status());
    }

    /// <summary>What the administrator types on the server when the service may not see a folder.</summary>
    static string Command(string path) => OperatingSystem.IsWindows() ? $"& \"{Places.Exe}\" allow '{path.Replace("'", "''")}'" : $"sudo sokol allow '{path.Replace("'", "'\\''")}'";

    /// <summary>The Slovenian order: č after c, š after s, ž after z. The program has no tables of languages.</summary>
    static string ByName(string n) => n.ToUpperInvariant().Replace("Č", "C\uFFFD").Replace("Ć", "C\uFFFE").Replace("Đ", "D\uFFFD").Replace("Š", "S\uFFFD").Replace("Ž", "Z\uFFFD");

    /// <summary>The folders in a folder, to click through. Without a path: where one can begin.</summary>
    static Web.Out Browse(string path)
    {
        if (path.Length == 0) return Json(w =>
        {
            w.WriteString("path", "");
            w.WriteStartArray("items");
            foreach (var (name, at) in Setup.Beginnings()) { w.WriteStartObject(); w.WriteString("name", name); w.WriteString("path", at); w.WriteEndObject(); }
            w.WriteEndArray();
        });
        if (!Path.IsPathFullyQualified(path) || path.StartsWith("\\\\") || path.StartsWith("//")) throw new No("Vpiši celo pot na strežniku.");
        path = Path.GetFullPath(path);
        string root = Path.GetPathRoot(path) ?? "", up = path == root ? "" : Path.GetDirectoryName(path) ?? "";
        var names = new List<string>();
        bool denied = false;
        try
        {
            foreach (var d in new DirectoryInfo(path).EnumerateDirectories("*", new EnumerationOptions { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint, IgnoreInaccessible = false }))
            {
                if (d.Name[0] is '.' or '$' || !Rules.IsText(d.Name)) continue;
                names.Add(d.Name);
                if (names.Count > MostNames) break;
            }
        }
        catch (UnauthorizedAccessException) { denied = true; }
        catch (DirectoryNotFoundException)
        {
            Disk.Mark(Disk.Raw(path), out denied);
            if (!denied) throw new No($"Mape {path} ni. Preveri črkovanje{(OperatingSystem.IsWindows() ? "" : "; velike in male črke so pomembne")}.");
        }
        catch (IOException e) { throw new No($"Mape {path} ni mogoče odpreti: {e.Message}"); }
        names = [.. names.OrderBy(ByName, StringComparer.Ordinal)];
        return Json(w =>
        {
            w.WriteString("path", path);
            w.WriteString("up", up);
            w.WriteBoolean("denied", denied);
            if (denied) w.WriteString("command", Command(path));
            w.WriteBoolean("more", names.Count > MostNames);
            w.WriteStartArray("items");
            foreach (string n in names.Take(MostNames)) { w.WriteStartObject(); w.WriteString("name", n); w.WriteString("path", Path.Join(path, n)); w.WriteEndObject(); }
            w.WriteEndArray();
        });
    }

    /// <summary>One folder before it is chosen: whether it can be, and how other computers open it.</summary>
    static Web.Out Look(string path)
    {
        string real = Setup.GoodFolder(path, [], out string why) ?? throw new No(why);
        string share = Setup.ShareOf(real);
        return Json(w => { w.WriteString("path", real); w.WriteString("share", share); });
    }

    // ---- choosing -----------------------------------------------------------------------------------------------------

    static (string Url, string? Key) Address(JsonElement j)
    {
        string url = Text(j, "url").Trim().TrimEnd('/'), key = Text(j, "key").Trim();
        if (url.Length == 0) return ("", "");
        if (!Settings.GoodUrl(url)) throw new No("Naslov SOVE mora biti takšen: http://192.168.1.10:8095");
        if (key.Length > 0 && !Setup.KeyForm().IsMatch(key)) throw new No("Ključ se začne s »sova_« in nima presledkov. Naredi ga skrbnik v SOVI.");
        var s = App.Now.Settings;
        if (key.Length == 0 && s.Key.Length == 0) throw new No("Vpiši še ključ iz SOVE.");
        if (key.Length == 0 && s.Url != url) throw new No("Naslov SOVE je drug, zato vpiši tudi ključ.");      // the old key must not go to a new address
        return (url, key.Length > 0 ? key : null);
    }

    static Web.Out Sova_(JsonElement j)
    {
        var (url, key) = Address(j);
        if (url.Length == 0) throw new No("Vpiši naslov SOVE.");
        var s = App.Now.Settings;
        using var sova = new Sova(url, key ?? Secret.Show(s.Key));
        var r = sova.Try(s.Roots.Count > 0 ? s.Roots[0].Name : "preizkus", out string why);
        return r is Reply.Taken or Reply.NeedFull ? Json(_ => { }) : throw new No(why);
    }

    static void Save(JsonElement j)
    {
        var (url, key) = Address(j);
        var roots = new List<Root>();
        foreach (var x in j.GetProperty("folders").EnumerateArray())
        {
            string typed = Text(x, "path"), share = Text(x, "share").Trim(), name = Text(x, "name").Trim();
            // A folder that is on the list already stays there also when its disk is away just now.
            string path = App.Now.Settings.Roots.Any(r => r.Path == typed) && !roots.Any(r => Setup.Overlap(r.Path, typed)) ? typed : Setup.GoodFolder(typed, roots, out string why) ?? throw new No(why);
            if (share.Length > 3) share = share.TrimEnd('\\');
            if (share.Length > 0 && !Setup.ShareForm().IsMatch(share)) throw new No($"Pot na drugih računalnikih za {path} mora biti takšna: \\\\streznik\\Narocila ali N:\\");
            if (name.Length == 0) name = Setup.NameFor(path, roots);
            if (!Settings.GoodName(name)) throw new No("Kratko ime: dovoljene so male črke brez č, š, ž, številke in vezaj, največ 40 znakov.");
            if (roots.Any(r => r.Name == name)) throw new No($"Kratko ime »{name}« ima že druga mapa.");
            roots.Add(new(name, path, share));
        }
        if (roots.Count > 50) throw new No("Največ 50 map.");
        if (!TimeOnly.TryParseExact(Text(j, "night"), ["HH:mm", "H:mm"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var night)) throw new No("Ura nočnega pregleda mora biti takšna: 02:00");
        string[] inside = [.. j.GetProperty("inside").EnumerateArray().Select(x => (x.GetString() ?? "").Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        if (inside.Length > 20 || inside.Any(i => i.Length > 100)) throw new No("Preveč imen map za slike in PDF.");
        App.Change(s =>
        {
            (s.Roots, s.Url, s.Night, s.Inside) = (roots, url, night, [.. inside]);
            if (key != null) s.Key = key.Length > 0 ? Secret.Hide(key) : "";
            return s;
        });
    }
}
