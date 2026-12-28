using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sokol;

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

    public static bool Yes(string what, bool usual = false)
    {
        while (true)
        {
            string s = Line(what + " (d = da, n = ne)", usual ? "d" : "n").ToLowerInvariant();
            if (s is "d" or "da" or "ja" or "y" or "yes") return true;
            if (s is "n" or "ne" or "no") return false;
            Console.WriteLine("  Vpiši d ali n.");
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
        if (!Environment.IsPrivilegedProcess && !OperatingSystem.IsWindows()) throw new SayException("Ta ukaz potrebuje skrbniške pravice. Pred ukaz napiši sudo.");
        if (!Environment.IsPrivilegedProcess)
            throw new SayException("Ta ukaz potrebuje skrbniške pravice. V meniju Start desno klikni PowerShell, izberi »Zaženi kot skrbnik« in poskusi znova.");
    }

    static Mutex? only;
    static FileStream? lockFile;

    /// <summary>Two setups at the same time would take the files from each other. Windows forgets this when the program ends, also when somebody closes the window.</summary>
    static void Alone()
    {
        if (!OperatingSystem.IsWindows())
        {
            try { lockFile = new FileStream("/run/sokol-setup.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); return; }
            catch (IOException) { }
        }
        else
        {
            only = new Mutex(false, @"Global\SokolSetup");
            try { if (only.WaitOne(0)) return; }
            catch (AbandonedMutexException) { return; }        // the other one was closed in the middle
        }
        throw new SayException("Nameščanje ali odstranjevanje že teče v drugem oknu. Dokončaj ga tam ali zapri tisto okno, potem poskusi znova. Tu ni bilo nič spremenjeno.");
    }

    // ---- setup --------------------------------------------------------------------------------------------------------

    public static int Install()
    {
        Admin();
        Alone();
        if (!OperatingSystem.IsWindows()) Linux.CheckSystem();
        var v = Environment.OSVersion.Version;
        if (OperatingSystem.IsWindows()) if (!Environment.Is64BitOperatingSystem || v.Build < 14393)
            throw new SayException($"Ta Windows je prestar (različica {v}). SOKOL potrebuje 64-bitni Windows Server 2016 ali novejši.");

        Settings s;
        bool again = File.Exists(Places.Settings);
        try { s = again ? Settings.Load(Places.Settings) : new Settings(); }
        catch (Exception e) when (e is JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            Console.WriteLine("Stare nastavitve so poškodovane, zato jih je treba vnesti znova.");
            (s, again) = (new Settings(), false);
        }

        Console.WriteLine($"SOKOL {App.Version}: namestitev");
        Console.WriteLine(again ? "Enter pusti staro vrednost v oglatih oklepajih." : "V oglatih oklepajih je predlog. Enter ga sprejme.");
        Console.WriteLine();

        AskSearch(s, again);
        string key = AskSova(s, again);
        AskFolders(s);

        string inside = string.Join(", ", s.Inside);
        if (s.Url.Length > 0) inside = Ask.Line("SOVA dobi slike in PDF samo iz map s tem imenom (več imen loči z vejico)", inside);
        s.Inside = [.. inside.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];
        while (true)
        {
            string t = Ask.Line("Ura nočnega pregleda", s.Night.ToString("HH:mm"));
            if (TimeOnly.TryParseExact(t, ["HH:mm", "H:mm"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var n)) { s.Night = n; break; }
            Console.WriteLine("  Ura mora biti takšna: 02:00");
        }

        Console.WriteLine();
        if (key.Length > 0) { TestSova(s, key); s.Key = Secret.Hide(key); }

        Copy(s);
        foreach (var g in s.Grants.Where(g => OperatingSystem.IsWindows() ? !s.Roots.Any(r => r.Path == g.Path) : !Linux.Needed(g, s.Roots)).ToArray()) TakeBack(s, g);     // folders that are not listed any more
        s.Save(Places.Settings);
        OpenPort(s.Port);
        StartAndWatch(s);
        Rights(s);
        Finish(s);
        return 0;
    }

    static void AskSearch(Settings s, bool again)
    {
        Console.WriteLine("Iskanje: ljudje v omrežju podjetja iščejo po teh mapah z oknom SOKOL na svojem računalniku.");
        Console.WriteLine("  Vsak v omrežju vidi IMENA vseh map in datotek, tudi brez prijave. Zato izberi samo mape, ki jih smejo videti vsi.");
        if (!Ask.Yes("Vklopim iskanje?", !again || s.Port != 0)) { s.Port = 0; return; }
        while (true)
        {
            if (int.TryParse(Ask.Line("  Vrata (številka, ki je na tem strežniku še prosta)", (s.Port == 0 ? 8098 : s.Port).ToString()), out int p) && p is >= 1024 and <= 65535) { s.Port = p; return; }
            Console.WriteLine("  Vpiši številko od 1024 do 65535.");
        }
    }

    /// <summary>Returns the key; both are empty without SOVA.</summary>
    static string AskSova(Settings s, bool again)
    {
        while (true)
        {
            string u = Ask.Line(s.Url.Length > 0 ? "Naslov SOVE (minus pomeni brez SOVE)" : "Naslov SOVE, na primer http://192.168.1.10:8095 (Enter = brez SOVE)", s.Url).TrimEnd('/');
            if (u is "" or "-")
            {
                if (s.Port == 0) { Console.WriteLine("  Brez iskanja in brez SOVE SOKOL ne bi delal ničesar."); AskSearch(s, false); if (s.Port == 0) continue; }
                (s.Url, s.Key) = ("", "");
                return "";
            }
            if (Settings.GoodUrl(u)) { s.Url = u; break; }
            Console.WriteLine("  Naslov mora biti takšen: http://192.168.1.10:8095");
        }
        if (s.Url.StartsWith("http:")) Console.WriteLine("  Opozorilo: povezava http ni šifrirana, zato je ključ v omrežju mogoče prebrati.");
        while (true)
        {
            string k = Ask.Hidden(s.Key.Length > 0 ? "Ključ iz SOVE (med pisanjem se ne vidi; Enter pusti starega)" : "Ključ iz SOVE (med pisanjem se ne vidi)");
            if (k.Length == 0 && s.Key.Length > 0)
            {
                try { return Secret.Show(s.Key); }
                catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or FormatException) { s.Key = ""; Console.WriteLine("  Starega ključa ni mogoče prebrati. Vnesi ga znova."); continue; }
            }
            if (KeyForm().IsMatch(k)) return k;
            Console.WriteLine("  Ključ se začne s »sova_« in nima presledkov. Naredi ga skrbnik v SOVI.");
        }
    }

    [GeneratedRegex(@"^sova_[\x21-\x7e]{1,500}$")]
    private static partial Regex KeyForm();

    static string Example => OperatingSystem.IsWindows() ? "D:\\Narocila" : "/srv/Narocila";

    static void AskFolders(Settings s)
    {
        var list = new List<Root>();
        Console.WriteLine($"Mape na tem strežniku. Pot je takšna, kot jo vidi ta strežnik, na primer {Example}");
        if (s.Roots.Count > 0) Console.WriteLine("  Enter obdrži mapo, minus (-) jo odstrani s seznama. Datotek se to ne dotakne.");
        foreach (var r in s.Roots)
        {
            string p = Ask.Line("Mapa", r.Path);
            if (p == "-") continue;
            if (GoodFolder(p, list) is { } full) list.Add(new(p == r.Path ? r.Name : AskName(s, full, r.Name, list), full, AskShare(s, full, p == r.Path ? r.Share : "")));
        }
        while (true)
        {
            string p = Ask.Line(list.Count == 0 ? "Mapa" : "Še ena mapa (Enter = ne)");
            if (p.Length == 0) { if (list.Count > 0) break; Console.WriteLine($"  Vpiši vsaj eno mapo, na primer {Example}"); continue; }
            if (GoodFolder(p, list) is { } full) list.Add(new(AskName(s, full, "", list), full, AskShare(s, full, "")));
        }
        s.Roots = list;
    }

    /// <summary>How the other computers open this folder. Without it the window can show a file but not open it.</summary>
    static string AskShare(Settings s, string path, string old)
    {
        if (s.Port == 0) return old;
        string hint = old.Length > 0 ? old : ShareOf(path);
        if (hint.Length == 0) Console.WriteLine("  Ta mapa ni v skupni rabi ali pa tega ne najdem. Vpiši, kako jo odpreš na drugem računalniku, na primer N:\\ ali \\\\streznik\\Narocila");
        else if (old.Length == 0 && !OperatingSystem.IsWindows() && Linux.Address() is { Length: > 0 } a) Console.WriteLine($"  Če Windows strežnika s tem imenom ne najde, namesto imena vpiši {a}");
        while (true)
        {
            string p = Ask.Line("  Pot do te mape na drugih računalnikih" + (hint.Length == 0 ? " (Enter = je ni)" : ""), hint);
            if (p.Length == 0) return "";
            if (ShareForm().IsMatch(p)) return p.Length > 3 ? p.TrimEnd('\\') : p;
            Console.WriteLine("  Pot mora biti takšna: \\\\streznik\\Narocila ali N:\\");
        }
    }

    [GeneratedRegex(@"^(\\\\[^\\/:*?""<>|]+\\[^\\/:*?""<>|]+(\\[^\\/:*?""<>|]+)*\\?|[A-Za-z]:\\([^\\/:*?""<>|]+\\?)*)$")]
    private static partial Regex ShareForm();

    /// <summary>The path over the network, from the folders that Windows shares. Hidden shares (D$) do not count. The nearest one is the best.</summary>
    static string ShareOf(string path)
    {
        if (!OperatingSystem.IsWindows()) return Linux.ShareOf(path);
        string best = "", at = path.TrimEnd('\\') + '\\';
        int length = 0;
        using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\LanmanServer\Shares");
        foreach (string name in k?.GetValueNames() ?? [])
        {
            if (name.EndsWith('$') || k!.GetValue(name) is not string[] l || l.FirstOrDefault(x => x.StartsWith("Path=")) is not { } p) continue;
            string shared = p[5..].TrimEnd('\\') + '\\';
            if (shared.Length <= length || !at.StartsWith(shared, StringComparison.OrdinalIgnoreCase)) continue;
            (best, length) = ($@"\\{Environment.MachineName}\{name}\{at[shared.Length..]}".TrimEnd('\\'), shared.Length);
        }
        return best;
    }

    /// <summary>Lets the service answer on its port, and lets only addresses of a local network through the firewall.</summary>
    static void OpenPort(int port)
    {
        if (!OperatingSystem.IsWindows()) { Linux.OpenPort(port); return; }
        ClosePort();
        if (port == 0) return;
        Console.WriteLine($"Odpiram vrata {port} za omrežje podjetja (požarni zid, pravilo »SOKOL«) ...");
        if (!Netsh("http", "add", "urlacl", $"url=http://+:{port}/", $"user={Scm.Account}")) Console.WriteLine("  Windows vrat ni dovolil. Glej »sokol status«.");
        if (!Netsh("advfirewall", "firewall", "add", "rule", "name=SOKOL", "dir=in", "action=allow", "protocol=TCP", $"localport={port}", "remoteip=localsubnet,10.0.0.0/8,172.16.0.0/12,192.168.0.0/16"))
            Console.WriteLine($"  Pravila za požarni zid ni bilo mogoče narediti. Če drugi računalniki SOKOLA ne najdejo, dovoli vrata TCP {port} v požarnem zidu, ki ga uporabljaš.");
    }

    static void ClosePort()
    {
        if (!OperatingSystem.IsWindows()) { Linux.ClosePort(); return; }
        Netsh("advfirewall", "firewall", "delete", "rule", "name=SOKOL");
        using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\HTTP\Parameters\UrlAclInfo");
        foreach (string url in k?.GetValueNames() ?? [])
        {
            // Only our own: the permission is for the account of this service.
            if (k!.GetValue(url) is byte[] b && Contains(b, Scm.Sid.Value)) Netsh("http", "delete", "urlacl", "url=" + url);
        }
    }

    static bool Contains(byte[] descriptor, SecurityIdentifier who)
    {
        var x = new byte[who.BinaryLength];
        who.GetBinaryForm(x, 0);
        return descriptor.AsSpan().IndexOf(x) >= 0;
    }

    static bool Netsh(params string[] a) => Command(["netsh", .. a], quiet: true);

    static string? GoodFolder(string p, List<Root> have)
    {
        if (!OperatingSystem.IsWindows()) return Linux.GoodFolder(p, have);
        string? Bad(string why) { Console.WriteLine("  " + why); return null; }
        if (p.StartsWith("\\\\")) return Bad("To je omrežna pot. Vpiši pot, kot jo ima ta strežnik sam, na primer D:\\Narocila");
        if (!Path.IsPathFullyQualified(p) || p.StartsWith('\\')) return Bad("Vnesi celo pot na tem strežniku, na primer D:\\Narocila");
        p = Path.GetFullPath(p);
        if (Path.GetPathRoot(p) != p) p = p.TrimEnd('\\');
        try
        {
            if (new DriveInfo(p[..1]).DriveType == DriveType.Network) return Bad("To je omrežni pogon. SOKOL mora teči na strežniku, na katerem so risbe, in tam potrebuje pravo pot.");
        }
        catch (ArgumentException) { return Bad("Takšnega pogona ni."); }
        if (File.Exists(p)) return Bad($"{p} je datoteka. Vpiši mapo.");
        if (!Directory.Exists(p)) return Bad($"Mape {p} ni. Preveri črkovanje.");
        string a = p.TrimEnd('\\') + '\\';
        foreach (var r in have)
        {
            string b = r.Path.TrimEnd('\\') + '\\';
            if (a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase)) return Bad($"Ta mapa se prekriva z mapo {r.Path}.");
        }
        return p;
    }

    static string AskName(Settings s, string path, string old, List<Root> have)
    {
        string hint = old;
        if (hint.Length == 0)
        {
            string plain = string.Concat(Path.GetFileName(path).ToLowerInvariant().Select(c => c switch { 'č' or 'ć' => 'c', 'š' => 's', 'ž' => 'z', 'đ' => 'd', _ => c }));
            hint = NotName().Replace(plain, "-").Trim('-');
            if (hint.Length == 0) hint = "risbe";
            if (hint.Length > 40) hint = hint[..40].Trim('-');
        }
        if (s.Url.Length == 0)                                  // only SOVA needs it, so nobody is asked
        {
            string free = hint;
            for (int i = 2; have.Any(r => r.Name == free); i++) free = hint[..Math.Min(hint.Length, 37)] + "-" + i;
            return free;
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
        if (!Ask.Yes("  Vseeno namestim? SOKOL bo poskušal sam, dokler SOVA ne odgovori"))
            throw new SayException("Končano. Nič ni bilo spremenjeno.");
    }

    static void Writable(string file) { if (File.Exists(file)) File.SetAttributes(file, FileAttributes.Normal); }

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
        if (!OperatingSystem.IsWindows())
        {
            bool had = Scm.State() != null;
            try { Linux.Copy(me, same); return; }
            catch { if (had) Scm.Start(); throw; }             // the old one goes on
        }
        try
        {
            Directory.CreateDirectory(Places.Program);
            if (!same)
            {
                Writable(Places.Exe + ".new");
                Writable(Places.Exe);
                File.Copy(me, Places.Exe + ".new", true);
                Writable(Places.Exe + ".new");                 // a copy keeps "read-only", and then the next update would not be possible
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
            if (access != "denied") { Console.WriteLine($"  {r.Path}: {(access == "away" ? "mape ni ali je prazna" : "ni odgovora")}. SOKOL bo poskušal naprej."); continue; }

            Console.WriteLine($"  {r.Path}: storitev je ne sme brati.");
            if (!OperatingSystem.IsWindows())
            {
                Scm.Stop();
                bool given = Linux.Allow(r, s), good = StartAndWatch(s).Any(x => x.GetProperty("name").GetString() == r.Name && x.GetProperty("access").GetString() == "ok");
                Console.WriteLine(good ? $"  {r.Path}: zdaj v redu" : given ? $"  {r.Path}: storitev je še vedno ne sme brati. Glej »sudo sokol status«." : "  Pravice ni. SOKOL te mape ne bo poznal, dokler je ne dobi.");
                continue;
            }
            var g = Choose(r);
            if (g == null) { Console.WriteLine("  Pravice ni. SOKOL te mape ne bo poznal, dokler je ne dobi."); continue; }
            Scm.Stop();                                        // the rights of an account are read when it starts
            Console.WriteLine("  Dajem pravico. Pri veliki mapi to lahko traja dolgo; ne zapiraj okna ...");
            if (!Command(GiveCommand(g.Value))) Console.WriteLine("  Ni uspelo. Zgoraj piše, zakaj.");
            else { s.Grants.Add(g.Value); s.Save(Places.Settings); }
            bool ok = StartAndWatch(s).Any(x => x.GetProperty("name").GetString() == r.Name && x.GetProperty("access").GetString() == "ok");
            Console.WriteLine(ok ? $"  {r.Path}: zdaj v redu" : $"  {r.Path}: storitev je še vedno ne sme brati. Glej »sokol status«.");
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

    /// <summary>Runs a program of Windows. What it says, in the language of the server, is only shown when it did not work.</summary>
    static bool Command(string[] c, bool quiet = false)
    {
        var p = new ProcessStartInfo(Path.Join(Environment.SystemDirectory, c[0] + ".exe")) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string a in c[1..]) p.ArgumentList.Add(a);
        using var run = Process.Start(p)!;
        using MemoryStream said = new(), wrong = new();
        var other = run.StandardError.BaseStream.CopyToAsync(wrong);
        run.StandardOutput.BaseStream.CopyTo(said);
        other.Wait();
        run.WaitForExit();
        if (run.ExitCode != 0 && !quiet) Console.WriteLine("    " + (Oem(said) + "\n" + Oem(wrong)).ReplaceLineEndings("\n").Trim().Replace("\n", "\n    "));
        return run.ExitCode == 0;
    }

    /// <summary>These programs still write in the old character set of the console.</summary>
    static unsafe string Oem(MemoryStream m)
    {
        byte[] b = m.ToArray();
        if (b.Length == 0) return "";
        var t = new char[b.Length];
        fixed (byte* from = b) fixed (char* to = t) return new(t, 0, MultiByteToWideChar(1, 0, from, b.Length, to, t.Length));
    }

    [LibraryImport("kernel32")]
    private static unsafe partial int MultiByteToWideChar(uint set, uint flags, byte* from, int length, char* to, int most);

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
        if (OperatingSystem.IsWindows() ? Command(TakeCommand(g)) : Linux.TakeBack(g)) { s.Grants.Remove(g); return; }
        Console.WriteLine("  Ni uspelo. Ko bo mapa spet dosegljiva, zaženi ta ukaz:");
        Console.WriteLine("    " + (OperatingSystem.IsWindows() ? Shown(TakeCommand(g)) : "sudo " + Linux.TakeShown(g)));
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
        Console.WriteLine("Nameščeno. SOKOL se odslej zažene sam ob vsakem zagonu strežnika. Stanje pokaže ta ukaz:");
        Console.WriteLine(OperatingSystem.IsWindows() ? $"  & \"{Places.Exe}\" status" : "  sudo sokol status");
        if (s.Port != 0) Console.WriteLine("Na računalnike daj program sokol-iskanje.exe. Ob prvem zagonu vpraša za naslov, ki piše zgoraj.");
    }

    // ---- status -------------------------------------------------------------------------------------------------------

    static string When(JsonElement j, string name, bool ago = true)
    {
        if (j.GetProperty(name).ValueKind == JsonValueKind.Null) return "od zagona SOKOLA še ne";
        var t = j.GetProperty(name).GetDateTime().ToLocalTime();
        var past = DateTime.Now - t;
        return $"{t:d. M. yyyy} ob {t:H:mm:ss}" + (!ago ? "" : past.TotalSeconds < 90 ? " (pravkar)" : past.TotalMinutes < 90 ? $" (pred {past.TotalMinutes:0} min)" : "");
    }

    /// <summary>What to type into the window. On Linux the number, because Windows computers often do not find a Linux server by its name.</summary>
    static string Address() => !OperatingSystem.IsWindows() && Linux.Address() is { Length: > 0 } a ? a : Environment.MachineName;

    /// <summary>Returns 0 when everything is in order, 1 when something is not.</summary>
    public static int Status()
    {
        Admin();
        if (Scm.State() is not { } st) throw new SayException("SOKOL ni nameščen. Namesti ga ukaz »" + (OperatingSystem.IsWindows() ? "sokol setup" : "sudo ./sokol setup") + "«.");
        if (st.State != 4)
        {
            Console.WriteLine(st.State is 2 or 3 ? "SOKOL se pravkar zaganja ali ustavlja. Poskusi čez pol minute." : OperatingSystem.IsWindows() ? "SOKOL NE TEČE. Po napaki ga Windows sam zažene čez eno minuto. Če se to ne zgodi, zaženi ta ukaz:\n  Start-Service Sokol"
                : "SOKOL NE TEČE. Po napaki ga Linux sam zažene čez nekaj sekund. Če se to ne zgodi, zaženi ta ukaz:\n  sudo systemctl start sokol");
            return 1;
        }
        if (ReadStatus(st.Pid) is not { } j) { Console.WriteLine("SOKOL teče, a stanja še ni zapisal. Poskusi čez nekaj sekund."); return 1; }
        bool good = true;
        Console.WriteLine($"SOKOL {j.GetProperty("version").GetString()} teče od {When(j, "started")}");
        if (j.GetProperty("port").GetInt32() is > 0 and int port)
        {
            string bad = j.GetProperty("searchTrouble").GetProperty("now").GetString()!;
            Console.WriteLine(bad.Length > 0 ? $"NAPAKA: {bad}" : $"Iskanje dela. Naslov za okno SOKOL: {Address()}" + (port == 8098 ? "" : $":{port}"));
            good &= bad.Length == 0;
        }
        else Console.WriteLine("Iskanje je izklopljeno. SOKOL samo pošilja imena risb SOVI.");
        int port2 = j.GetProperty("port").GetInt32();
        foreach (var f in j.GetProperty("folders").EnumerateArray())
        {
            void Say(string a, string b) => Console.WriteLine($"  {a + ":",-26}{b}");
            Console.WriteLine();
            Console.WriteLine($"{f.GetProperty("path").GetString()}  (kratko ime: {f.GetProperty("name").GetString()})");
            bool listed = f.GetProperty("listed").GetBoolean();
            bool sova = f.GetProperty("sova").GetBoolean();
            if (port2 > 0) Say("datotek", N(f.GetProperty("files").GetInt64()) + (listed ? "" : " do zdaj, prvi seznam še nastaja"));
            Say("od tega risb".Substring(port2 > 0 ? 0 : 8), N(f.GetProperty("drawings").GetInt64()) + (listed || port2 > 0 ? "" : " do zdaj, prvi seznam še nastaja"));
            if (sova) Say("zadnji stik s SOVO", When(f, "contact"));
            if (sova) Say("ves seznam v SOVI", When(f, "sent"));
            if (sova && f.GetProperty("pending").GetInt32() is > 0 and int p) Say("čaka na pošiljanje", N(p));
            Say("zadnja sprememba", When(f, "change"));
            bool night = f.GetProperty("night").ValueKind != JsonValueKind.Null;
            Say("zadnji nočni pregled", When(f, "night") + (night ? $", razlik: {N(f.GetProperty("nightDifferences").GetInt64())}" : ""));
            int u = f.GetProperty("unread").GetInt32();
            Say("map brez pravice branja", u == 0 ? "0" : $"{N(u)} (njihovih datotek ni na seznamu)");
            string last = "";
            string at = "";
            foreach (string t in sova ? (string[])["folderTrouble", "sovaTrouble"] : ["folderTrouble"])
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

    /// <summary>
    /// PowerShell gives "D:\My folder\" to a program as D:\My folder", because \" means a quotation mark there. People get this from the Tab key.
    /// No folder has a quotation mark in its name, so it can only be this.
    /// </summary>
    static string Whole(string typed) { string p = typed.Trim().Trim('"'); return p.Length == 2 && p[1] == ':' ? p + "\\" : p; }

    /// <summary>Counts, sends nothing. For the first try before installing, with the rights of the person who runs it.</summary>
    public static int Check(string[] folders)
    {
        var s = new Settings { Port = 1 };                      // count everything
        if (folders.Length == 0 && Environment.IsPrivilegedProcess && File.Exists(Places.Settings)) s = Settings.Load(Places.Settings);
        else if (folders.Length == 0) folders = [Ask.Line("Mapa, na primer " + Example)];
        foreach (string typed in folders)
        {
            string p = Whole(typed);
            if (File.Exists(p)) throw new SayException($"{p} je datoteka. Vpiši mapo.");
            if (!Directory.Exists(p)) throw new SayException($"Mape {p} ni. Preveri črkovanje.");
            s.Roots.Add(new("mapa", Path.GetFullPath(p), ""));
        }
        foreach (var r in s.Roots)
        {
            Console.WriteLine($"Pregledujem {r.Path} ... (Ctrl+C prekine)");
            var f = new Folder(r, s);
            Dictionary<string, int> kinds;
            try { kinds = f.CountOnce(); }
            catch (AwayException e) { throw new SayException(e.Message); }
            Console.WriteLine($"  datotek: {N(f.Count)}, od tega risb: {N(f.Drawings)}, map: {N(f.Dirs)}, čas: {f.FirstSeconds:0.0} s");
            if (kinds.Count > 0) Console.WriteLine("  Risbe po vrstah:");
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
        if (Scm.State() == null && !Directory.Exists(Places.Program) && !Directory.Exists(Places.Data)) throw new SayException("SOKOL ni nameščen.");
        Alone();
        if (!Ask.Yes("Odstranim SOKOLA s tega strežnika? Tvojih datotek se to ne dotakne")) throw new SayException("Nič ni bilo spremenjeno.");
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
        ClosePort();
        if (!OperatingSystem.IsWindows())
        {
            Linux.Remove();
            Directory.Delete(Places.Program, true);            // Linux lets a running program delete its own file
            if (all) foreach (string d in (string[])[Places.Data, Places.Logs]) if (Directory.Exists(d)) Directory.Delete(d, true);
            Console.WriteLine("SOKOL je odstranjen." + (all ? "" : $" Nastavitve so ostale v {Places.Data}, dnevnik v {Places.Logs}."));
            return 0;
        }
        Scm.Delete();
        EventLog.Unregister();
        bool later = false;
        if (Directory.Exists(Places.Program)) foreach (string f in Directory.GetFiles(Places.Program)) Writable(f);
        if (string.Equals(Environment.ProcessPath, Places.Exe, StringComparison.OrdinalIgnoreCase))
        {
            // A running program cannot delete its own file, but it can move it away. Windows deletes it at the next start.
            string away = Path.Join(Path.GetPathRoot(Places.Exe), "Windows", "Temp", $"sokol-{Guid.NewGuid():N}.exe");
            File.Move(Places.Exe, away);
            later = MoveFileExW(away, null, 4);
        }
        if (Directory.Exists(Places.Program)) Directory.Delete(Places.Program, true);
        if (all && Directory.Exists(Places.Data)) Directory.Delete(Places.Data, true);
        Console.WriteLine("SOKOL je odstranjen." + (all ? "" : $" Nastavitve in dnevnik so ostali v {Places.Data}."));
        if (later) Console.WriteLine("Zadnjo začasno datoteko izbriše Windows ob naslednjem zagonu strežnika.");
        return 0;
    }

    [LibraryImport("kernel32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MoveFileExW(string from, string? to, uint flags);
}
