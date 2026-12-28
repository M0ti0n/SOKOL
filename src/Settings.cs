using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sokol;

/// <summary>Where things are. The service may read the settings and write only into the "log" folder.</summary>
static class Places
{
    public static string Program => OperatingSystem.IsWindows() ? Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Sokol") : Linux.Program;
    public static string Exe => Path.Join(Program, OperatingSystem.IsWindows() ? "sokol.exe" : "sokol");
    public static string Data = !OperatingSystem.IsWindows() ? Linux.Data : Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Sokol");
    public static string Settings => Path.Join(Data, "settings.json");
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
    public int Port;                                           // where the search answers; 0: there is no search
    public List<Root> Roots = [];
    public List<string> Inside = ["RISBE"];
    public TimeOnly Night = new(2, 0);
    public List<Grant> Grants = [];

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
            Url = j.GetProperty("url").GetString()!,
            Key = j.GetProperty("key").GetString()!,
            Inside = [.. j.GetProperty("inside").EnumerateArray().Select(x => x.GetString()!)],
            Night = TimeOnly.ParseExact(j.GetProperty("night").GetString()!, "HH:mm"),
            Roots = [.. j.GetProperty("folders").EnumerateArray().Select(x => new Root(x.GetProperty("name").GetString()!, x.GetProperty("path").GetString()!, x.TryGetProperty("share", out var h) ? h.GetString()! : ""))],
            Port = j.TryGetProperty("port", out var o) ? o.GetInt32() : 0,
        };
        if (j.TryGetProperty("grants", out var g))
            s.Grants = [.. g.EnumerateArray().Select(x => new Grant(x.GetProperty("path").GetString()!, x.GetProperty("group").GetString()!))];
        if (s.Url.Length > 0 && !GoodUrl(s.Url) || s.Url.Length == 0 && s.Port == 0 || s.Port is < 0 or > 65535 || s.Roots.Count == 0 || !s.Roots.All(r => GoodName(r.Name))) throw new FormatException("settings");
        return s;
    }

    public void Save(string path)
    {
        using var m = new MemoryStream();
        using (var w = new Utf8JsonWriter(m, new() { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("url", Url);
            w.WriteString("key", Key);
            w.WriteNumber("port", Port);
            w.WriteStartArray("folders");
            foreach (var r in Roots) { w.WriteStartObject(); w.WriteString("name", r.Name); w.WriteString("path", r.Path); w.WriteString("share", r.Share); w.WriteEndObject(); }
            w.WriteEndArray();
            w.WriteStartArray("inside");
            foreach (string i in Inside) w.WriteStringValue(i);
            w.WriteEndArray();
            w.WriteString("night", Night.ToString("HH:mm"));
            w.WriteStartArray("grants");
            foreach (var g in Grants) { w.WriteStartObject(); w.WriteString("path", g.Path); w.WriteString("group", g.Group); w.WriteEndObject(); }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        App.WriteFile(path, Encoding.UTF8.GetString(m.ToArray()));
        if (path == Places.Data + "/settings.json" && !OperatingSystem.IsWindows()) Linux.OnlyService(path);
    }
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
