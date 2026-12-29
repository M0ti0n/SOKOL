using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sokol;

/// <summary>
/// Where things are. What the setup decided (port, rights, the code for the first sign-in) belongs to the administrator, and the service may only read it.
/// What is chosen on the page belongs to the service, in the folder "nastavitve"; the setup never writes there.
/// </summary>
static class Places
{
    public static string Program => OperatingSystem.IsWindows() ? Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Sokol") : Linux.Program;
    public static string Exe => Path.Join(Program, OperatingSystem.IsWindows() ? "sokol.exe" : "sokol");
    public static string Data = !OperatingSystem.IsWindows() ? Linux.Data : Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Sokol");
    public static string Installed => Path.Join(Data, "install.json");
    public static string Ca => Path.Join(Data, "ca.crt");               // what the PCs have to trust for https; no key in it
    public static string Old => Path.Join(Data, "settings.json");      // of 0.3.0 and before; the tests use it too
    public static string Own => Data == Linux.Data ? Linux.Own : Path.Join(Data, "nastavitve");
    public static string Settings => Path.Join(Own, "settings.json");
    public static string Last => Path.Join(Own, "settings.last.json");  // the one before, if something happens to it
    public static string Logs => Data == Linux.Data ? Linux.Logs : Path.Join(Data, "log");
    public static string Status => Path.Join(Logs, "status.json");
    public static string Log(int i) => Path.Join(Logs, i == 0 ? "sokol.log" : $"sokol.{i}.log");
}

/// <summary>A chosen folder. Share is the way other computers open it, for example \\streznik\Narocila or N:\; it can be empty.</summary>
readonly record struct Root(string Name, string Path, string Share);

/// <summary>A right that the setup gave, so that uninstall can take it back. Group is empty when it was given on the folder itself.</summary>
readonly record struct Grant(string Path, string Group);

sealed partial class Settings
{
    public string Url = "", Key = "";                          // SOVA; empty: without it. The key is encrypted by Windows for this computer
    public int Port;                                           // where the page and the search answer; from the setup. 0 is only for tests: nothing answers
    public List<Root> Roots = [];
    public List<string> Inside = ["RISBE"];
    public TimeOnly Night = new(2, 0);
    public List<Grant> Grants = [];                            // only read, from 0.3.0
    public string Password = "", Used = "";                    // both as they come from Guard; "Used" is the last code that somebody signed in with

    [GeneratedRegex(@"^https?://(\[[0-9a-fA-F:.]+\]|[^/\s:@?#\[\]]+)(:\d{1,5})?$")]
    private static partial Regex UrlForm();
    public static bool GoodUrl(string u) => UrlForm().IsMatch(u) && Uri.TryCreate(u, UriKind.Absolute, out _);

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{0,39}$")]
    private static partial Regex NameForm();
    public static bool GoodName(string n) => NameForm().IsMatch(n);

    public static Settings Load(string path)
    {
        using var d = JsonDocument.Parse(File.ReadAllBytes(path));
        var j = d.RootElement;
        var s = new Settings
        {
            Url = j.GetProperty("url").GetString() ?? throw new FormatException(),
            Key = j.GetProperty("key").GetString()!,
            Inside = [.. j.GetProperty("inside").EnumerateArray().Select(x => x.GetString()!)],
            Night = TimeOnly.ParseExact(j.GetProperty("night").GetString()!, "HH:mm"),
            Roots = [.. j.GetProperty("folders").EnumerateArray().Select(x => new Root(x.GetProperty("name").GetString()!, x.GetProperty("path").GetString()!, x.TryGetProperty("share", out var h) ? h.GetString()! : ""))],
            Port = j.TryGetProperty("port", out var o) ? o.GetInt32() : 0,
            Password = j.TryGetProperty("password", out var p) ? p.GetString()! : "",
            Used = j.TryGetProperty("used", out var u) ? u.GetString()! : "",
        };
        if (j.TryGetProperty("grants", out var g))
            s.Grants = [.. g.EnumerateArray().Select(x => new Grant(x.GetProperty("path").GetString()!, x.GetProperty("group").GetString()!))];
        if (s.Url.Length > 0 && !GoodUrl(s.Url) || s.Port is < 0 or > 65535 || !s.Roots.All(r => GoodName(r.Name))) throw new FormatException("settings");
        return s;
    }

    static bool Broken(Exception e) => e is JsonException or FormatException or KeyNotFoundException or InvalidOperationException;

    /// <summary>What the service works with. Nothing chosen yet is not an error: then only the page is there.</summary>
    public static Settings Now()
    {
        Settings? s = null;
        foreach (string file in (string[])[Places.Settings, Places.Last])
        {
            if (!File.Exists(file)) continue;
            try { s = Load(file); break; }
            catch (Exception e) when (Broken(e)) { Sokol.Log.Problem($"Datoteka z nastavitvami je poškodovana: {file}. " + (file == Places.Settings ? "Vzamem prejšnjo." : "Nastavitve je treba vnesti znova.")); }
        }
        s ??= File.Exists(Places.Old) ? Load(Places.Old) : new Settings();
        s.Port = Installation.Read()?.Port ?? (File.Exists(Places.Old) ? Load(Places.Old).Port : 0);
        return s;
    }

    /// <summary>For the setup, which only wants to know: null when there are none or they cannot be read.</summary>
    public static Settings? Peek()
    {
        foreach (string file in (string[])[Places.Settings, Places.Last, Places.Old])
        {
            try { if (File.Exists(file)) return Load(file); }
            catch (Exception e) when (Broken(e) || e is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    /// <summary>The key for SOVA as it is sent.</summary>
    public string PlainKey() => Key.Length > 0 ? Secret.Show(Key) : Environment.GetEnvironmentVariable("SOKOL_KEY") ?? "";

    public Settings Copy() => (Settings)MemberwiseClone();

    static bool Whole(string file) { try { Load(file); return true; } catch (Exception e) when (Broken(e)) { return false; } }

    public void Save()
    {
        using var m = new MemoryStream();
        using (var w = new Utf8JsonWriter(m, new() { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("url", Url);
            w.WriteString("key", Key);
            w.WriteString("password", Password);
            w.WriteString("used", Used);
            w.WriteStartArray("folders");
            foreach (var r in Roots) { w.WriteStartObject(); w.WriteString("name", r.Name); w.WriteString("path", r.Path); w.WriteString("share", r.Share); w.WriteEndObject(); }
            w.WriteEndArray();
            w.WriteStartArray("inside");
            foreach (string i in Inside) w.WriteStringValue(i);
            w.WriteEndArray();
            w.WriteString("night", Night.ToString("HH:mm"));
            w.WriteEndObject();
        }
        if (File.Exists(Places.Settings) && Whole(Places.Settings)) File.Copy(Places.Settings, Places.Last, true);
        App.WriteFile(Places.Settings, Encoding.UTF8.GetString(m.ToArray()));
    }
}

/// <summary>What the setup decided. Only the administrator writes it; the service reads it.</summary>
sealed class Installation
{
    public int Port;
    public string Code = "";                                   // for the first sign-in on the page, as Guard.Short makes it
    public List<Grant> Grants = [];
    public int Https;                                          // the port for https; 0: there is none
    public string[] Names = [];                                // of this server, that the certificate is for

    /// <summary>null: there is none, or it is broken.</summary>
    public static Installation? Read()
    {
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllBytes(Places.Installed));
            var j = d.RootElement;
            return new()
            {
                Port = j.GetProperty("port").GetInt32(),
                Code = j.GetProperty("code").GetString()!,
                Https = j.TryGetProperty("https", out var h) ? h.GetInt32() : 0,
                Names = j.TryGetProperty("names", out var n) ? [.. n.EnumerateArray().Select(x => x.GetString()!)] : [],
                Grants = [.. j.GetProperty("grants").EnumerateArray().Select(x => new Grant(x.GetProperty("path").GetString()!, x.GetProperty("group").GetString()!))],
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { return null; }
    }

    public void Save()
    {
        using var m = new MemoryStream();
        using (var w = new Utf8JsonWriter(m, new() { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteNumber("port", Port);
            w.WriteString("code", Code);
            w.WriteNumber("https", Https);
            w.WriteStartArray("names");
            foreach (string n in Names) w.WriteStringValue(n);
            w.WriteEndArray();
            w.WriteStartArray("grants");
            foreach (var g in Grants) { w.WriteStartObject(); w.WriteString("path", g.Path); w.WriteString("group", g.Group); w.WriteEndObject(); }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        App.WriteFile(Places.Installed, Encoding.UTF8.GetString(m.ToArray()));
        if (Places.Data == Linux.Data && !OperatingSystem.IsWindows()) Linux.OnlyService(Places.Installed);
    }
}

/// <summary>Passwords and codes, kept so that nobody can read them back.</summary>
static class Guard
{
    const int Turns = 600_000;
    const string Letters = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";              // without those that look alike

    public static string Hash(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        return $"pbkdf2-sha256${Turns}${Convert.ToBase64String(salt)}${Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(password, salt, Turns, HashAlgorithmName.SHA256, 32))}";
    }

    public static bool Fits(string password, string kept)
    {
        var p = kept.Split('$');
        if (p.Length != 4 || !int.TryParse(p[1], out int turns)) return false;
        byte[] want = Convert.FromBase64String(p[3]);
        return CryptographicOperations.FixedTimeEquals(Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(p[2]), turns, HashAlgorithmName.SHA256, want.Length), want);
    }

    /// <summary>Ten letters by chance; nobody can try them all, so a quick hash is enough.</summary>
    public static string NewCode() { string s = RandomNumberGenerator.GetString(Letters, 10); return s[..5] + "-" + s[5..]; }

    public static string Short(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("SOKOL code " + string.Concat(code.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit)))));
}

/// <summary>
/// Windows' encryption (DPAPI) for this computer. Only somebody who may read the settings file on this very server can get the key back.
/// Linux has nothing like it that every server would have, so there only the rights of the folder protect the key: root and the service may read it.
/// </summary>
static unsafe partial class Secret
{
    static readonly byte[] Purpose = "SOKOL key for SOVA"u8.ToArray();

    const string Open = "plain:";

    public static string Hide(string key) => !OperatingSystem.IsWindows() ? Open + key : Convert.ToBase64String(Turn(Encoding.UTF8.GetBytes(key), true));
    public static string Show(string hidden) => !OperatingSystem.IsWindows() ? hidden.StartsWith(Open) ? hidden[Open.Length..] : throw new FormatException("key") : Encoding.UTF8.GetString(Turn(Convert.FromBase64String(hidden), false));

    static byte[] Turn(byte[] data, bool hide)
    {
        fixed (byte* d = data, p = Purpose)
        {
            Blob i = new() { Size = data.Length, Data = d }, e = new() { Size = Purpose.Length, Data = p }, o = default;
            const uint flags = 1 | 4;                          // never a window; for the computer, not for one user
            if (!(hide ? CryptProtectData(&i, 0, &e, 0, 0, flags, &o) : CryptUnprotectData(&i, 0, &e, 0, 0, flags, &o)))
                throw new CryptographicException(Marshal.GetLastPInvokeError());
            try { return new Span<byte>(o.Data, o.Size).ToArray(); }
            finally { LocalFree((nint)o.Data); }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Blob { public int Size; public byte* Data; }

    [LibraryImport("crypt32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(Blob* i, nint about, Blob* purpose, nint reserved, nint prompt, uint flags, Blob* o);

    [LibraryImport("crypt32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(Blob* i, nint about, Blob* purpose, nint reserved, nint prompt, uint flags, Blob* o);

    [LibraryImport("kernel32")]
    private static partial nint LocalFree(nint p);
}
