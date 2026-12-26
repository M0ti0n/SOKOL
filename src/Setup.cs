using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sraka;

/// <summary>A message for the person at the keyboard; the command ends.</summary>
sealed class SayException(string what) : Exception(what);

/// <summary>Questions on the screen.</summary>
static class Ask
{
    public static string Line(string what, string old = "")
    {
        Console.Write(old.Length > 0 ? $"{what} [{old}]: " : $"{what}: ");
        string? s = Console.ReadLine() ?? throw new SayException("Ni odgovora, zato končujem. Nič več ni bilo spremenjeno.");
        s = s.Trim().Trim('"').Trim();
        return s.Length > 0 ? s : old;
    }

    public static bool Yes(string what)
    {
        while (true)
        {
            string s = Line(what + " (d = da, n = ne)", "n").ToLowerInvariant();
            if (s is "d" or "da") return true;
            if (s is "n" or "ne") return false;
        }
    }

    /// <summary>Nothing of it is shown, not even stars.</summary>
    public static string Hidden(string what)
    {
        Console.Write(what + ": ");
        if (Console.IsInputRedirected) { string? l = Console.ReadLine(); Console.WriteLine(); return l?.Trim() ?? ""; }
        var b = new StringBuilder();
        while (true)
        {
            var k = Console.ReadKey(true);
            if (k.Key == ConsoleKey.Enter) break;
            if (k.Key == ConsoleKey.Backspace) { if (b.Length > 0) b.Length--; }
            else if (k.Key == ConsoleKey.Escape) b.Clear();
            else if (!char.IsControl(k.KeyChar)) b.Append(k.KeyChar);
        }
        Console.WriteLine(b.Length == 0 ? "" : $"(vneseno, znakov: {b.Length})");
        return b.ToString().Trim();
    }
}

static partial class Setup
{
    public static string N(long n) => n.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', '.');

    static void Admin()
    {
        if (!OperatingSystem.IsWindows()) throw new SayException("Ta ukaz dela samo v sistemu Windows.");
        if (!Environment.IsPrivilegedProcess)
            throw new SayException("Ta ukaz potrebuje skrbniške pravice. V meniju Start desno klikni PowerShell, izberi »Zaženi kot skrbnik« in poskusi znova.");
    }

    // ---- setup --------------------------------------------------------------------------------------------------------

    public static int Install()
    {
        Admin();
        var v = Environment.OSVersion.Version;
        if (!Environment.Is64BitOperatingSystem || v.Build < 14393)
            throw new SayException($"Ta Windows je prestar (različica {v}). SRAKA potrebuje 64-bitni Windows Server 2016 ali novejši.");

        Settings s;
        bool again = File.Exists(Places.Settings);
        try { s = again ? Settings.Load(Places.Settings) : new Settings(); }
        catch (Exception e) when (e is JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            Console.WriteLine("Stare nastavitve so poškodovane, zato jih je treba vnesti znova.");
            (s, again) = (new Settings(), false);
        }

        Console.WriteLine($"SRAKA {App.Version}: namestitev");
        Console.WriteLine(again ? "Enter pusti staro vrednost v oglatih oklepajih." : "V oglatih oklepajih je predlog. Enter ga sprejme.");
        Console.WriteLine();

        while (true)
        {
            string u = Ask.Line("Naslov SOVE, na primer http://192.168.1.10:8095", s.Url).TrimEnd('/');
            if (Settings.GoodUrl(u)) { s.Url = u; break; }
            Console.WriteLine("  Naslov mora biti takšen: http://192.168.1.10:8095");
        }
        if (s.Url.StartsWith("http:")) Console.WriteLine("  Opozorilo: povezava http ni šifrirana, zato je ključ v omrežju mogoče prebrati.");

        string key = "";
        while (true)
        {
            string k = Ask.Hidden(s.Key.Length > 0 ? "Ključ iz SOVE (med pisanjem se ne vidi; Enter pusti starega)" : "Ključ iz SOVE (med pisanjem se ne vidi)");
            if (k.Length == 0 && s.Key.Length > 0)
            {
                try { key = Secret.Show(s.Key); break; }
                catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or FormatException) { s.Key = ""; Console.WriteLine("  Starega ključa ni mogoče prebrati. Vnesi ga znova."); continue; }
            }
            if (KeyForm().IsMatch(k)) { key = k; break; }
            Console.WriteLine("  Ključ se začne s »sova_« in nima presledkov. Naredi ga skrbnik v SOVI.");
        }

        AskFolders(s);

        string inside = Ask.Line("Slike in PDF štejejo samo v mapah s tem imenom (več imen loči z vejico)", string.Join(", ", s.Inside));
        s.Inside = [.. inside.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];
        while (true)
        {
            string t = Ask.Line("Ura nočnega pregleda", s.Night.ToString("HH:mm"));
            if (TimeOnly.TryParseExact(t, ["HH:mm", "H:mm"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var n)) { s.Night = n; break; }
            Console.WriteLine("  Ura mora biti takšna: 02:00");
        }

        Console.WriteLine();
        TestSova(s, key);
        s.Key = Secret.Hide(key);

        Copy(s);
        foreach (var g in s.Grants.Where(g => !s.Roots.Any(r => r.Path == g.Path)).ToArray()) TakeBack(s, g);     // folders that are not listed any more
        s.Save(Places.Settings);
        StartAndWatch(s);
        Rights(s);
        Finish(s);
        return 0;
    }

    [GeneratedRegex(@"^sova_[\x21-\x7e]{1,500}$")]
    private static partial Regex KeyForm();

    static void AskFolders(Settings s)
    {
        var list = new List<Root>();
        Console.WriteLine("Mape z risbami. Pot je takšna, kot jo vidi ta strežnik, na primer D:\\Narocila");
        if (s.Roots.Count > 0) Console.WriteLine("  Enter obdrži mapo, minus (-) jo odstrani s seznama. Risb se to ne dotakne.");
        foreach (var r in s.Roots)
        {
            string p = Ask.Line("Mapa", r.Path);
            if (p == "-") continue;
            if (GoodFolder(p, list) is { } full) list.Add(new(p == r.Path ? r.Name : AskName(full, r.Name, list), full));
        }
        while (true)
        {
            string p = Ask.Line(list.Count == 0 ? "Mapa" : "Še ena mapa (Enter = ne)");
            if (p.Length == 0) { if (list.Count > 0) break; continue; }
            if (GoodFolder(p, list) is { } full) list.Add(new(AskName(full, "", list), full));
        }
        s.Roots = list;
    }

    static string? GoodFolder(string p, List<Root> have)
    {
        string? Bad(string why) { Console.WriteLine("  " + why); return null; }
        if (!Path.IsPathFullyQualified(p) || p.StartsWith('\\')) return Bad("Vnesi celo pot na tem strežniku, na primer D:\\Narocila");
        p = Path.GetFullPath(p);
        if (Path.GetPathRoot(p) != p) p = p.TrimEnd('\\');
        try
        {
            if (new DriveInfo(p[..1]).DriveType == DriveType.Network) return Bad("To je omrežni pogon. SRAKA mora teči na strežniku, na katerem so risbe, in tam potrebuje pravo pot.");
        }
        catch (ArgumentException) { return Bad("Takšnega pogona ni."); }
        if (!Directory.Exists(p)) return Bad($"Mape {p} ni. Preveri črkovanje.");
        string a = p.TrimEnd('\\') + '\\';
        foreach (var r in have)
        {
            string b = r.Path.TrimEnd('\\') + '\\';
            if (a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase)) return Bad($"Ta mapa se prekriva z mapo {r.Path}.");
        }
        return p;
    }

    static string AskName(string path, string old, List<Root> have)
    {
        string hint = old;
        if (hint.Length == 0)
        {
            string plain = string.Concat(Path.GetFileName(path).ToLowerInvariant().Select(c => c switch { 'č' or 'ć' => 'c', 'š' => 's', 'ž' => 'z', 'đ' => 'd', _ => c }));
            hint = NotName().Replace(plain, "-").Trim('-');
            if (hint.Length == 0) hint = "risbe";
            if (hint.Length > 40) hint = hint[..40].Trim('-');
        }
        while (true)
        {
            string n = Ask.Line("  Kratko ime te mape za SOVO", hint);
            if (!Settings.GoodName(n)) Console.WriteLine("  Dovoljene so male črke brez č, š, ž, številke in vezaj, največ 40 znakov.");
            else if (have.Any(r => r.Name == n)) Console.WriteLine("  To ime ima že druga mapa.");
            else return n;
        }
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotName();

    static void TestSova(Settings s, string key)
    {
        Console.WriteLine($"Preverjam SOVO na {s.Url} ...");
        using var sova = new Sova(s.Url, key);
        var r = sova.Try(s.Roots[0].Name, out string why);
        if (r is Reply.Taken or Reply.NeedFull) { Console.WriteLine("  V redu: SOVA odgovarja in sprejme ključ."); return; }
        Console.WriteLine("  " + why);
        if (!Ask.Yes("  Vseeno namestim? SRAKA bo poskušala sama, dokler SOVA ne odgovori"))
            throw new SayException("Končano. Nič ni bilo spremenjeno.");
    }

    /// <summary>Program and folders. The service may read the settings and write only into the "log" folder.</summary>
    static void Copy(Settings s)
    {
        string me = Environment.ProcessPath!;
        bool same = string.Equals(me, Places.Exe, StringComparison.OrdinalIgnoreCase);
        if (Scm.State() != null)
        {
            Console.WriteLine("Ustavljam storitev ...");
            Scm.Stop();
        }
        Console.WriteLine(same ? "Shranjujem nastavitve ..." : $"Kopiram program v {Places.Program} ...");
        try
        {
            Directory.CreateDirectory(Places.Program);
            if (!same)
            {
                File.Copy(me, Places.Exe + ".new", true);
                for (int i = 0; ; i++)
                {
                    try { File.Move(Places.Exe + ".new", Places.Exe, true); break; }
                    catch (Exception e) when (i < 20 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(500); }    // a virus scanner may still hold it
                }
            }
        }
        catch
        {
            if (Scm.State() != null) Scm.Start();              // the old one goes on
            throw;
        }
        var data = Directory.CreateDirectory(Places.Data);
        if ((data.Attributes & FileAttributes.ReparsePoint) != 0) throw new SayException($"{Places.Data} je povezava na drugo mapo. Izbriši jo in poskusi znova.");
        Protect(data, FileSystemRights.ReadAndExecute);
        Protect(Directory.CreateDirectory(Places.Logs), FileSystemRights.Modify);
        EventLog.Register();
        Scm.Install();
    }

    static void Protect(DirectoryInfo dir, FileSystemRights service)
    {
        const InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var a = new DirectorySecurity();
        a.SetAccessRuleProtection(true, false);
        a.SetOwner(admins);
        a.AddAccessRule(new(admins, FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        a.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
        a.AddAccessRule(new(Scm.Sid.Value, service, all, PropagationFlags.None, AccessControlType.Allow));
        dir.SetAccessControl(a);
    }

    static JsonElement? ReadStatus(int pid)
    {
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllBytes(Places.Status));
            return pid != 0 && d.RootElement.GetProperty("pid").GetInt32() == pid ? d.RootElement.Clone() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Starts the service and waits until it says what it sees with its own rights.</summary>
    static List<JsonElement> StartAndWatch(Settings s, int seconds = 30)
    {
        try { Scm.Start(); }
        catch (Win32Exception e) when (e.NativeErrorCode == 1069)
        {
            throw new SayException("Windows računu storitve ne dovoli prijave. Pravilnik na tem strežniku mora dovoliti »Log on as a service« za »NT SERVICE\\ALL SERVICES«. Povej to skrbniku domene.");
        }
        List<JsonElement> f = [];
        for (int i = 0; i < seconds * 5; i++)
        {
            Thread.Sleep(200);
            if (Scm.State() is { } st && ReadStatus(st.Pid) is { } j)
            {
                f = [.. j.GetProperty("folders").EnumerateArray()];
                if (f.Count == s.Roots.Count && f.All(x => x.GetProperty("access").GetString() != "wait")) return f;
            }
        }
        return f;
    }

    static void Rights(Settings s)
    {
        Console.WriteLine($"Preverjam, ali račun storitve ({Scm.Account}) sme brati mape ...");
        foreach (var r in s.Roots)
        {
            string access = StartAndWatch(s).FirstOrDefault(x => x.GetProperty("name").GetString() == r.Name) is { ValueKind: JsonValueKind.Object } j ? j.GetProperty("access").GetString()! : "?";
            if (access == "ok") { Console.WriteLine($"  {r.Path}: v redu"); continue; }
            if (access != "denied") { Console.WriteLine($"  {r.Path}: {(access == "away" ? "mape ni ali je prazna" : "ni odgovora")}. SRAKA bo poskušala naprej."); continue; }

            Console.WriteLine($"  {r.Path}: storitev je ne sme brati.");
            var g = Choose(r);
            if (g == null) { Console.WriteLine("  Pravice ni. SRAKA te mape ne bo poznala, dokler je ne dobi."); continue; }
            Scm.Stop();                                        // the rights of an account are read when it starts
            Console.WriteLine("  Dajem pravico. Pri veliki mapi to lahko traja dolgo; ne zapiraj okna ...");
            if (!Command(GiveCommand(g.Value))) Console.WriteLine("  Ni uspelo. Zgoraj piše, zakaj.");
            else { s.Grants.Add(g.Value); s.Save(Places.Settings); }
            bool ok = StartAndWatch(s).Any(x => x.GetProperty("name").GetString() == r.Name && x.GetProperty("access").GetString() == "ok");
            Console.WriteLine(ok ? $"  {r.Path}: zdaj v redu" : $"  {r.Path}: storitev je še vedno ne sme brati. Glej »sraka status«.");
        }
    }

    /// <summary>First an existing local group that may read, because that changes nothing in the folder. Otherwise a right on the folder.</summary>
    static Grant? Choose(Root r)
    {
        foreach (string group in Groups(r.Path))
        {
            var g = new Grant(r.Path, group);
            Console.WriteLine($"  Skupina »{group}« na tem strežniku mapo že sme brati. Ta ukaz storitev doda v skupino; v mapi se nič ne spremeni:");
            Console.WriteLine("    " + Shown(GiveCommand(g)));
            if (Ask.Yes("  Ga izvedem?")) return g;
        }
        var own = new Grant(r.Path, "");
        Console.WriteLine("  Ta ukaz storitvi dovoli samo gledati imena v tej mapi in njenih podmapah. Vsebine datotek s tem ne more brati:");
        Console.WriteLine("    " + Shown(GiveCommand(own)));
        return Ask.Yes("  Ga izvedem?") ? own : null;
    }

    static string[] GiveCommand(Grant g) => g.Group.Length > 0
        ? ["net", "localgroup", g.Group, Scm.Account, "/add"]
        : ["icacls", g.Path, "/grant", $"{Scm.Account}:(CI)(RX)", "/Q"];

    static string[] TakeCommand(Grant g) => g.Group.Length > 0
        ? ["net", "localgroup", g.Group, Scm.Account, "/delete"]
        : ["icacls", g.Path, "/remove:g", Scm.Account, "/Q"];

    static string Shown(string[] c) => string.Join(' ', c.Select(x => x.AsSpan().IndexOfAny(" ():\\") >= 0 ? $"\"{x}\"" : x));

    static bool Command(string[] c)
    {
        var p = new ProcessStartInfo(Path.Join(Environment.SystemDirectory, c[0] + ".exe")) { UseShellExecute = false };
        foreach (string a in c[1..]) p.ArgumentList.Add(a);
        using var run = Process.Start(p)!;
        run.WaitForExit();
        return run.ExitCode == 0;
    }

    /// <summary>Local groups of this server that may read the folder and nothing more.</summary>
    static List<string> Groups(string path)
    {
        var good = new List<string>();
        try
        {
            const FileSystemRights read = FileSystemRights.ReadAndExecute, more = FileSystemRights.Write | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
            var rules = new DirectoryInfo(path).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToArray();
            foreach (var who in rules.GroupBy(x => (SecurityIdentifier)x.IdentityReference))
            {
                if (who.Any(x => x.AccessControlType == AccessControlType.Deny || (x.FileSystemRights & more) != 0)) continue;
                if (!who.Any(x => (x.FileSystemRights & read) == read && x.InheritanceFlags.HasFlag(InheritanceFlags.ContainerInherit))) continue;
                if (LocalGroup(who.Key) is { } name) good.Add(name);
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException) { }
        return good;
    }

    static unsafe string? LocalGroup(SecurityIdentifier sid)
    {
        byte[] b = new byte[sid.BinaryLength];
        sid.GetBinaryForm(b, 0);
        char* name = stackalloc char[260], domain = stackalloc char[260];
        uint n = 260, d = 260, use = 0;
        fixed (byte* p = b) if (!LookupAccountSidW(null, p, name, &n, domain, &d, &use)) return null;
        return use == 4 && string.Equals(new string(domain), Environment.MachineName, StringComparison.OrdinalIgnoreCase) ? new string(name) : null;    // 4: a local group; not the ones that come with Windows
    }

    [LibraryImport("advapi32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool LookupAccountSidW(string? server, byte* sid, char* name, uint* n, char* domain, uint* d, uint* use);

    static void TakeBack(Settings s, Grant g)
    {
        Console.WriteLine($"Jemljem nazaj pravico za {g.Path} ...");
        if (Command(TakeCommand(g))) { s.Grants.Remove(g); return; }
        Console.WriteLine("  Ni uspelo. Ko bo mapa spet dosegljiva, zaženi ta ukaz:");
        Console.WriteLine("    " + Shown(TakeCommand(g)));
    }

    static void Finish(Settings s)
    {
        Console.WriteLine("Delam prvi seznam (počakam največ eno minuto; naprej dela sam) ...");
        for (int i = 0; i < 300; i++)
        {
            if (Scm.State() is { } st && ReadStatus(st.Pid) is { } j && j.GetProperty("folders").EnumerateArray().All(f => f.GetProperty("listed").GetBoolean())) break;
            Thread.Sleep(200);
        }
        Console.WriteLine();
        Status();
        Console.WriteLine();
        Console.WriteLine("Nameščeno. SRAKA se odslej zažene sama ob vsakem zagonu strežnika. Stanje pokaže ta ukaz:");
        Console.WriteLine($"  & \"{Places.Exe}\" status");
    }

    // ---- status -------------------------------------------------------------------------------------------------------

    static string When(JsonElement j, string name, bool ago = true)
    {
        if (j.GetProperty(name).ValueKind == JsonValueKind.Null) return "od zagona SRAKE še ne";
        var t = j.GetProperty(name).GetDateTime().ToLocalTime();
        var past = DateTime.Now - t;
        return $"{t:d. M. yyyy} ob {t:H:mm:ss}" + (!ago ? "" : past.TotalSeconds < 90 ? " (pravkar)" : past.TotalMinutes < 90 ? $" (pred {past.TotalMinutes:0} min)" : "");
    }

    /// <summary>Returns 0 when everything is in order, 1 when something is not.</summary>
    public static int Status()
    {
        Admin();
        if (Scm.State() is not { } st) throw new SayException("SRAKA ni nameščena. Namesti jo ukaz »sraka setup«.");
        if (st.State != 4)
        {
            Console.WriteLine(st.State is 2 or 3 ? "SRAKA se pravkar zaganja ali ustavlja. Poskusi čez pol minute." : "SRAKA NE TEČE. Po napaki jo Windows sam zažene čez eno minuto. Če se to ne zgodi, zaženi ta ukaz:\n  Start-Service Sraka");
            return 1;
        }
        if (ReadStatus(st.Pid) is not { } j) { Console.WriteLine("SRAKA teče, a stanja še ni zapisala. Poskusi čez nekaj sekund."); return 1; }
        bool good = true;
        Console.WriteLine($"SRAKA {j.GetProperty("version").GetString()} teče od {When(j, "started")}");
        foreach (var f in j.GetProperty("folders").EnumerateArray())
        {
            void Say(string a, string b) => Console.WriteLine($"  {a + ":",-26}{b}");
            Console.WriteLine();
            Console.WriteLine($"{f.GetProperty("path").GetString()}  (v SOVI: {f.GetProperty("name").GetString()})");
            bool listed = f.GetProperty("listed").GetBoolean();
            Say("risb", N(f.GetProperty("files").GetInt64()) + (listed ? "" : " do zdaj, prvi seznam še nastaja"));
            Say("zadnji stik s SOVO", When(f, "contact"));
            Say("ves seznam v SOVI", When(f, "sent"));
            if (f.GetProperty("pending").GetInt32() is > 0 and int p) Say("čaka na pošiljanje", N(p));
            Say("zadnja sprememba", When(f, "change"));
            bool night = f.GetProperty("night").ValueKind != JsonValueKind.Null;
            Say("zadnji nočni pregled", When(f, "night") + (night ? $", razlik: {N(f.GetProperty("nightDifferences").GetInt64())}" : ""));
            int u = f.GetProperty("unread").GetInt32();
            Say("map brez pravice branja", u == 0 ? "0" : $"{N(u)} (njihovih risb ni na seznamu)");
            string last = "";
            string at = "";
            foreach (string t in (string[])["folderTrouble", "sovaTrouble"])
            {
                var x = f.GetProperty(t);
                if (x.GetProperty("now").GetString() is { Length: > 0 } now) { good = false; Console.WriteLine($"  NAPAKA od {When(x, "at")}: {now}"); }
                else if (x.GetProperty("last").GetString() is { Length: > 0 } l && string.CompareOrdinal(x.GetProperty("at").GetString(), at) > 0) (last, at) = ($"{l} (rešeno; začelo se je {When(x, "at", false)})", x.GetProperty("at").GetString()!);
            }
            Say("zadnja težava", last.Length > 0 ? last : "ni je bilo");
        }
        return good ? 0 : 1;
    }

    // ---- check --------------------------------------------------------------------------------------------------------

    /// <summary>Counts, sends nothing. For the first try before installing, with the rights of the person who runs it.</summary>
    public static int Check(string[] folders)
    {
        var s = new Settings();
        if (folders.Length == 0 && OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess && File.Exists(Places.Settings)) s = Settings.Load(Places.Settings);
        else if (folders.Length == 0) folders = [Ask.Line("Mapa z risbami, na primer D:\\Narocila")];
        foreach (string p in folders)
        {
            if (!Directory.Exists(p)) throw new SayException($"Mape {p} ni. Preveri črkovanje.");
            s.Roots.Add(new("mapa", Path.GetFullPath(p)));
        }
        foreach (var r in s.Roots)
        {
            Console.WriteLine($"Pregledujem {r.Path} ... (Ctrl+C prekine)");
            var f = new Folder(r, s);
            Dictionary<string, int> kinds;
            try { kinds = f.CountOnce(); }
            catch (AwayException e) { throw new SayException(e.Message); }
            Console.WriteLine($"  risb: {N(f.Count)}, map: {N(f.Dirs)}, čas: {f.FirstSeconds:0.0} s");
            foreach (var (k, n) in kinds.OrderByDescending(x => x.Value)) Console.WriteLine($"  {k,-6} {N(n),12}");
            if (f.Unread > 0) Console.WriteLine($"  map, ki jih ti ne smeš brati: {N(f.Unread)}");
        }
        Console.WriteLine("Nič ni bilo poslano in nič spremenjeno.");
        return 0;
    }

    // ---- uninstall ----------------------------------------------------------------------------------------------------

    public static int Uninstall()
    {
        Admin();
        if (Scm.State() == null && !Directory.Exists(Places.Program) && !Directory.Exists(Places.Data)) throw new SayException("SRAKA ni nameščena.");
        if (!Ask.Yes("Odstranim SRAKO s tega strežnika? Risb se to ne dotakne")) throw new SayException("Nič ni bilo spremenjeno.");
        bool all = Ask.Yes("Izbrišem tudi nastavitve, ključ in dnevnik?");
        Console.WriteLine("Ustavljam in odstranjujem storitev ...");
        Scm.Stop();
        if (File.Exists(Places.Settings))
        {
            try
            {
                var s = Settings.Load(Places.Settings);
                foreach (var g in s.Grants.ToArray()) TakeBack(s, g);       // while the service is there: Windows still knows its name
                s.Save(Places.Settings);
            }
            catch (Exception e) when (e is JsonException or FormatException or KeyNotFoundException or InvalidOperationException) { Console.WriteLine("Nastavitve so poškodovane, zato ne vem, ali je treba kakšno pravico vzeti nazaj."); }
        }
        Scm.Delete();
        EventLog.Unregister();
        bool later = false;
        if (string.Equals(Environment.ProcessPath, Places.Exe, StringComparison.OrdinalIgnoreCase))
        {
            // A running program cannot delete its own file, but it can move it away. Windows deletes it at the next start.
            string away = Path.Join(Path.GetPathRoot(Places.Exe), "Windows", "Temp", $"sraka-{Guid.NewGuid():N}.exe");
            File.Move(Places.Exe, away);
            later = MoveFileExW(away, null, 4);
        }
        if (Directory.Exists(Places.Program)) Directory.Delete(Places.Program, true);
        if (all && Directory.Exists(Places.Data)) Directory.Delete(Places.Data, true);
        Console.WriteLine("SRAKA je odstranjena." + (all ? "" : $" Nastavitve in dnevnik so ostali v {Places.Data}."));
        if (later) Console.WriteLine("Zadnjo začasno datoteko izbriše Windows ob naslednjem zagonu strežnika.");
        return 0;
    }

    [LibraryImport("kernel32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MoveFileExW(string from, string? to, uint flags);
}
