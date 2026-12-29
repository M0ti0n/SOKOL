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
        s = s.Trim().Trim('"', '\uFEFF').Trim();              // the second one: PowerShell puts it before what is piped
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

    /// <summary>Asks nothing: everything that somebody has to choose is chosen on the page.</summary>
    public static int Install(string[] args)
    {
        Admin();
        Alone();
        if (!OperatingSystem.IsWindows()) Linux.CheckSystem();
        var v = Environment.OSVersion.Version;
        if (OperatingSystem.IsWindows()) if (!Environment.Is64BitOperatingSystem || v.Build < 14393)
            throw new SayException($"Ta Windows je prestar (različica {v}). SOKOL potrebuje 64-bitni Windows Server 2016 ali novejši.");

        var i = Installation.Read();
        var old = Settings.Peek();
        bool again = i != null || old != null;
        i ??= new() { Port = old?.Port ?? 0, Grants = old?.Grants ?? [] };              // from 0.3.0
        Console.WriteLine($"SOKOL {App.Version}: {(again ? "posodobitev" : "namestitev")}");
        if (Scm.State() != null)
        {
            Console.WriteLine("Ustavljam storitev ...");
            Scm.Stop();
        }
        try
        {
            if (args.Length > 0) i.Port = int.TryParse(args[0], out int p) && p is >= 1024 and <= 65535 ? p : throw new SayException($"Vrata so številka od 1024 do 65535, na primer: {Me} setup 8198");
            else if (i.Port == 0) i.Port = FreePort();
            if (i.Port != 0 && !Free(i.Port)) throw new SayException($"Vrata {i.Port} že uporablja drug program. Za ukaz napiši drugo številko, na primer: {Me} setup {i.Port + 100}");
            Copy();
        }
        catch { if (Scm.State() != null) Scm.Start(); throw; }                          // the old one goes on
        if (old is { Roots.Count: > 0 })
            foreach (var g in i.Grants.Where(g => OperatingSystem.IsWindows() ? !old.Roots.Any(r => Overlap(r.Path, g.Path)) : !Linux.Needed(g, old.Roots)).ToArray()) TakeBack(i, g);      // folders that are not chosen any more
        string code = "";
        if (old == null || old.Password.Length == 0) i.Code = Guard.Short(code = Guard.NewCode());
        i.Save();
        OpenPort(i);
        Start();
        if (i.Https != 0 && !OperatingSystem.IsWindows()) Linux.Https(i.Port, i.Https, i.Names);        // maybe the port is another one now, or another app has written the settings of Caddy anew
        if (WaitFor(j => j.GetProperty("folders").EnumerateArray().All(f => f.GetProperty("access").GetString() != "wait"), 30) is { } j && File.Exists(Places.Settings) && File.Exists(Places.Old)) File.Delete(Places.Old);

        Console.WriteLine();
        int bad = Status();
        Console.WriteLine();
        Console.WriteLine(again ? "Posodobljeno. Nastavitve so ostale." : "Nameščeno. SOKOL se odslej zažene sam ob vsakem zagonu strežnika.");
        if (code.Length > 0) ShowCode(i.Port, code, again ? "Zdaj odpri nastavitve v brskalniku in izberi geslo zanje:" : "Zdaj odpri to stran v brskalniku na kateremkoli računalniku v omrežju in izberi mape:");
        return again && code.Length == 0 ? bad : 0;
    }

    /// <summary>What somebody types once on a Windows PC, so that the browser trusts this server.</summary>
    public static string Trust(int port) => $"Invoke-WebRequest http://{Address()}:{port}/ca.crt -OutFile $env:TEMP\\sokol-ca.crt; Import-Certificate -FilePath $env:TEMP\\sokol-ca.crt -CertStoreLocation Cert:\\CurrentUser\\Root";

    /// <summary>
    /// https as in the other apps of the family: a certificate from the server's own CA, plain http stays. On Linux through Caddy, which the other apps on that server use too; on Windows with what Windows has.
    /// Safe to run again, for example when the server has got another name or number. "sokol https off" takes it away.
    /// </summary>
    public static int Https(string[] args)
    {
        Admin();
        if (Scm.State() == null || Installation.Read() is not { } i) throw new SayException("SOKOL ni nameščen. Najprej ga namesti ukaz »sokol setup«.");
        Alone();
        if (args is ["off"])
        {
            if (i.Https == 0) { Console.WriteLine("https ni vklopljen."); return 0; }
            NoHttps(i);
            i.Save();
            OpenPort(i);
            if (OperatingSystem.IsWindows()) { Scm.Stop(); Start(); }
            Console.WriteLine("https je izklopljen. Naslov brez njega dela naprej.");
            return 0;
        }
        string[] names = args.Length > 0 ? [.. args.Select(a => a.ToLowerInvariant())] : [.. new[] { Environment.MachineName.ToLowerInvariant(), OperatingSystem.IsWindows() ? WindowsAddress() : Linux.Address() }.Where(n => n.Length > 0).Distinct()];
        if (names.FirstOrDefault(n => !HostForm().IsMatch(n)) is { } bad) throw new SayException($"»{bad}« ni ime ali številka strežnika. Primer: {Me} https streznik 192.168.1.10");
        int port = i.Https;
        for (int p = 8446; port == 0 && p < 8500; p++) if (Free(p)) port = p;
        if (port == 0) throw new SayException("Ne najdem prostih vrat za https.");
        if (!OperatingSystem.IsWindows())
        {
            if (!Linux.Https(i.Port, port, names)) return 1;
        }
        else
        {
            Console.WriteLine("Delam certifikat ...");
            string thumb = Certificates.Make(names, Places.Ca);
            Netsh("http", "delete", "sslcert", $"ipport=0.0.0.0:{port}");
            if (!Command(["netsh", "http", "add", "sslcert", $"ipport=0.0.0.0:{port}", $"certhash={thumb}", "appid={5d0b9c52-7a54-4f0e-9c38-4a1d8a1f8446}", "certstorename=MY"])) throw new SayException("Windows certifikata ni sprejel. Zgoraj piše, zakaj.");
        }
        (i.Https, i.Names) = (port, names);
        i.Save();
        OpenPort(i);
        if (OperatingSystem.IsWindows()) { Scm.Stop(); Start(); WaitFor(j => j.GetProperty("port").GetInt32() == i.Port, 30); }
        Console.WriteLine();
        Console.WriteLine("https dela:");
        foreach (string n in names) Console.WriteLine($"  https://{n}:{port}");
        Console.WriteLine();
        if (!OperatingSystem.IsWindows()) Console.WriteLine("Računalniki, ki že zaupajo certifikatu KOS, GNEZDA, SOVE ali DETELA s tega strežnika, ne potrebujejo ničesar.");
        Console.WriteLine("Na računalniku z Windows, ki temu strežniku še ne zaupa, enkrat zaženi ta ukaz v PowerShellu in klikni Da:");
        Console.WriteLine("  " + Trust(i.Port));
        Console.WriteLine("Potem povsem zapri brskalnik in odpri zgornji naslov. Naslov brez https dela naprej.");
        return 0;
    }

    /// <summary>Takes away what "sokol https" made.</summary>
    static void NoHttps(Installation i)
    {
        if (i.Https == 0) return;
        if (!OperatingSystem.IsWindows()) Linux.NoHttps();
        else { Netsh("http", "delete", "sslcert", $"ipport=0.0.0.0:{i.Https}"); Certificates.Remove(); }
        if (File.Exists(Places.Ca)) File.Delete(Places.Ca);
        (i.Https, i.Names) = (0, []);
    }

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9.-]{0,251}[a-z0-9])?$")]
    private static partial Regex HostForm();

    /// <summary>The number of this server in the network, or empty.</summary>
    static string WindowsAddress()
    {
        try
        {
            foreach (var n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                var p = n.GetIPProperties();
                if (n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && p.GatewayAddresses.Any(x => x.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork))
                    return p.UnicastAddresses.FirstOrDefault(x => x.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)?.Address.ToString() ?? "";
            }
        }
        catch (System.Net.NetworkInformation.NetworkInformationException) { }
        return "";
    }

    static void ShowCode(int port, string code, string what)
    {
        Console.WriteLine(what);
        Console.WriteLine();
        Console.WriteLine($"  Naslov:  http://{Address()}:{port}/#nastavitve");
        Console.WriteLine($"  Koda:    {code}");
        Console.WriteLine();
        Console.WriteLine("Koda velja za eno prijavo. Novo naredi ukaz: " + (OperatingSystem.IsWindows() ? $"& \"{Places.Exe}\" password" : "sudo sokol password"));
    }

    /// <summary>How a command begins in a message.</summary>
    static string Me => OperatingSystem.IsWindows() ? "sokol" : "sudo sokol";

    static bool Free(int port)
    {
        try { using var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Any, port) { ExclusiveAddressUse = OperatingSystem.IsWindows() }; l.Start(); l.Stop(); return true; }
        catch (System.Net.Sockets.SocketException) { return false; }
    }

    static int FreePort()
    {
        for (int p = 8098; p < 9100; p += 100) if (Free(p)) return p;
        throw new SayException($"Ne najdem prostih vrat. Številko napiši za ukaz, na primer: {Me} setup 18098");
    }

    /// <summary>A new code for the page: the first sign-in, or somebody forgot the password. The old password is good until the code is used.</summary>
    public static int Password()
    {
        Admin();
        if (Scm.State() == null || Installation.Read() is not { } i) throw new SayException("SOKOL ni nameščen.");
        string code = Guard.NewCode();
        i.Code = Guard.Short(code);
        i.Save();
        ShowCode(i.Port, code, "Odpri nastavitve v brskalniku, vpiši kodo in izberi novo geslo:");
        return 0;
    }

    /// <summary>Lets the service see the names in a folder. The page shows this command when somebody chooses a folder that it may not see.</summary>
    public static int Allow(string[] args)
    {
        Admin();
        if (Scm.State() == null || Installation.Read() is not { } i) throw new SayException("SOKOL ni nameščen. Najprej ga namesti ukaz »sokol setup«.");
        Alone();
        string p = Whole(args.Length > 0 ? string.Join(' ', args) : Ask.Line("Mapa, na primer " + Example));
        if (GoodFolder(p, [], out string why) is not { } path) throw new SayException(why);
        bool again;
        if (!OperatingSystem.IsWindows())
        {
            if (!Linux.Allow(path, i, out again)) { Console.WriteLine("Pravice ni. SOKOL te mape ne vidi."); return 1; }
        }
        else
        {
            if (Choose(path) is not { } g) { Console.WriteLine("Nič ni bilo spremenjeno."); return 1; }
            Console.WriteLine("  Dajem pravico. Pri veliki mapi to lahko traja dolgo; ne zapiraj okna ...");
            if (!Command(GiveCommand(g))) { Console.WriteLine("  Ni uspelo. Zgoraj piše, zakaj."); return 1; }
            if (!i.Grants.Contains(g)) i.Grants.Add(g);
            i.Save();
            again = g.Group.Length > 0;
        }
        if (again) { Scm.Stop(); Start(); }                    // who is in a group is read when the service starts
        Console.WriteLine($"V redu: SOKOL sme gledati mapo {path}. Pojdi nazaj na stran z nastavitvami." + (again ? " Tam se prijavi znova." : ""));
        return 0;
    }

    static string Example => OperatingSystem.IsWindows() ? "D:\\Narocila" : "/srv/Narocila";

    [GeneratedRegex(@"^sova_[\x21-\x7e]{1,500}$")]
    public static partial Regex KeyForm();

    [GeneratedRegex(@"^(\\\\[^\\/:*?""<>|]+\\[^\\/:*?""<>|]+(\\[^\\/:*?""<>|]+)*\\?|[A-Za-z]:\\([^\\/:*?""<>|]+\\?)*)$")]
    public static partial Regex ShareForm();

    /// <summary>The path over the network, from the folders that Windows shares. Hidden shares (D$) do not count. The nearest one is the best.</summary>
    public static string ShareOf(string path)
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

    /// <summary>Where one can begin to look for a folder: what is shared, then the disks.</summary>
    public static IEnumerable<(string, string)> Beginnings()
    {
        if (!OperatingSystem.IsWindows()) { foreach (var x in Linux.Beginnings()) yield return x; yield break; }
        using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\LanmanServer\Shares"))
            foreach (string name in k?.GetValueNames() ?? [])
                if (!name.EndsWith('$') && k!.GetValue(name) is string[] l && l.FirstOrDefault(x => x.StartsWith("Path=")) is { } p && p.Length > 7 && p[6] == ':') yield return ($"{p[5..]}  (v skupni rabi: {name})", p[5..]);
        foreach (var d in DriveInfo.GetDrives()) if (d.DriveType is DriveType.Fixed or DriveType.Removable) yield return (d.Name, d.Name);
    }

    /// <summary>Lets the service answer on its port, and lets only addresses of a local network through the firewall.</summary>
    static void OpenPort(Installation i)
    {
        int port = i.Port;
        if (!OperatingSystem.IsWindows()) { Linux.OpenPort(i.Https == 0 ? [port] : [port, i.Https]); return; }
        ClosePort();
        if (port == 0) return;
        Console.WriteLine($"Odpiram vrata {port} za omrežje podjetja (požarni zid, pravilo »SOKOL«) ...");
        if (!Netsh("http", "add", "urlacl", $"url=http://+:{port}/", $"user={Scm.Account}")) Console.WriteLine("  Windows vrat ni dovolil. Glej »sokol status«.");
        if (i.Https != 0 && !Netsh("http", "add", "urlacl", $"url=https://+:{i.Https}/", $"user={Scm.Account}")) Console.WriteLine("  Windows vrat za https ni dovolil. Glej dnevnik.");
        if (!Netsh("advfirewall", "firewall", "add", "rule", "name=SOKOL", "dir=in", "action=allow", "protocol=TCP", $"localport={port}{(i.Https == 0 ? "" : "," + i.Https)}", "remoteip=localsubnet,10.0.0.0/8,172.16.0.0/12,192.168.0.0/16"))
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

    /// <summary>One of them lies in the other, or they are the same.</summary>
    public static bool Overlap(string a, string b)
    {
        if (!OperatingSystem.IsWindows()) return Linux.Under(a, b) || Linux.Under(b, a);
        (a, b) = (a.TrimEnd('\\') + '\\', b.TrimEnd('\\') + '\\');
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The path as it is kept, or null and why it cannot be used.</summary>
    public static string? GoodFolder(string p, List<Root> have, out string why)
    {
        why = "";
        if (!OperatingSystem.IsWindows()) return Linux.GoodFolder(p, have, out why);
        static string? Bad(string what, out string why) { why = what; return null; }
        if (p.StartsWith("\\\\")) return Bad("To je omrežna pot. Vpiši pot, kot jo ima ta strežnik sam, na primer D:\\Narocila", out why);
        if (!Path.IsPathFullyQualified(p) || p.StartsWith('\\')) return Bad("Vnesi celo pot na tem strežniku, na primer D:\\Narocila", out why);
        p = Path.GetFullPath(p);
        if (Path.GetPathRoot(p) != p) p = p.TrimEnd('\\');
        try
        {
            if (new DriveInfo(p[..1]).DriveType == DriveType.Network) return Bad("To je omrežni pogon. SOKOL mora teči na strežniku, na katerem so risbe, in tam potrebuje pravo pot.", out why);
        }
        catch (ArgumentException) { return Bad("Takšnega pogona ni.", out why); }
        if (File.Exists(p)) return Bad($"{p} je datoteka. Vpiši mapo.", out why);
        if (!Directory.Exists(p) && !(Disk.Mark(Disk.Raw(p), out bool denied) == null && denied)) return Bad($"Mape {p} ni. Preveri črkovanje.", out why);
        foreach (var r in have) if (Overlap(p, r.Path)) return Bad($"Ta mapa se prekriva z mapo {r.Path}.", out why);
        return p;
    }

    /// <summary>A short name for SOVA from the name of the folder, one that no other folder has.</summary>
    public static string NameFor(string path, List<Root> have)
    {
        string plain = string.Concat(Path.GetFileName(path).ToLowerInvariant().Select(c => c switch { 'č' or 'ć' => 'c', 'š' => 's', 'ž' => 'z', 'đ' => 'd', _ => c }));
        string hint = NotName().Replace(plain, "-").Trim('-');
        if (hint.Length > 37) hint = hint[..37].Trim('-');
        if (hint.Length == 0) hint = "risbe";
        string free = hint;
        for (int i = 2; have.Any(r => r.Name == free); i++) free = hint + "-" + i;
        return free;
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotName();

    static void Writable(string file) { if (File.Exists(file)) File.SetAttributes(file, FileAttributes.Normal); }

    /// <summary>Program and folders. The service may read what the setup decided, and write only into its log and its own settings.</summary>
    static void Copy()
    {
        string me = Environment.ProcessPath!;
        bool same = string.Equals(me, Places.Exe, StringComparison.OrdinalIgnoreCase);
        if (!same) Console.WriteLine($"Kopiram program v {Places.Program} ...");
        if (!OperatingSystem.IsWindows()) { Linux.Copy(me, same); return; }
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
        var data = Directory.CreateDirectory(Places.Data);
        if ((data.Attributes & FileAttributes.ReparsePoint) != 0) throw new SayException($"{Places.Data} je povezava na drugo mapo. Izbriši jo in poskusi znova.");
        Protect(data, FileSystemRights.ReadAndExecute);
        Protect(Directory.CreateDirectory(Places.Logs), FileSystemRights.Modify);
        Protect(Directory.CreateDirectory(Places.Own), FileSystemRights.Modify);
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

    static void Start()
    {
        try { Scm.Start(); }
        catch (Win32Exception e) when (e.NativeErrorCode == 1069)
        {
            throw new SayException("Windows računu storitve ne dovoli prijave. Pravilnik na tem strežniku mora dovoliti »Log on as a service« za »NT SERVICE\\ALL SERVICES«. Povej to skrbniku domene.");
        }
    }

    /// <summary>Waits until the service has written down what somebody wants to know. null: it did not come.</summary>
    static JsonElement? WaitFor(Func<JsonElement, bool> what, int seconds)
    {
        for (int i = 0; i < seconds * 5; i++)
        {
            if (Scm.State() is { } st && ReadStatus(st.Pid) is { } j && what(j)) return j;
            Thread.Sleep(200);
        }
        return null;
    }

    /// <summary>First an existing local group that may read, because that changes nothing in the folder. Otherwise a right on the folder.</summary>
    static Grant? Choose(string path)
    {
        foreach (string group in Groups(path))
        {
            var g = new Grant(path, group);
            Console.WriteLine($"  Skupina »{group}« na tem strežniku mapo že sme brati. Ta ukaz storitev doda v skupino; v mapi se nič ne spremeni:");
            Console.WriteLine("    " + Shown(GiveCommand(g)));
            if (Ask.Yes("  Ga izvedem?", true)) return g;
        }
        var own = new Grant(path, "");
        Console.WriteLine("  Ta ukaz storitvi dovoli samo gledati imena v tej mapi in njenih podmapah. Vsebine datotek s tem ne more brati:");
        Console.WriteLine("    " + Shown(GiveCommand(own)));
        return Ask.Yes("  Ga izvedem?", true) ? own : null;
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

    static void TakeBack(Installation s, Grant g)
    {
        Console.WriteLine($"Jemljem nazaj pravico za {g.Path} ...");
        if (OperatingSystem.IsWindows() ? Command(TakeCommand(g)) : Linux.TakeBack(g)) { s.Grants.Remove(g); return; }
        Console.WriteLine("  Ni uspelo. Ko bo mapa spet dosegljiva, zaženi ta ukaz:");
        Console.WriteLine("    " + (OperatingSystem.IsWindows() ? Shown(TakeCommand(g)) : "sudo " + Linux.TakeShown(g)));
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
    public static string Address() => !OperatingSystem.IsWindows() && Linux.Address() is { Length: > 0 } a ? a : Environment.MachineName;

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
            Console.WriteLine(bad.Length > 0 ? $"NAPAKA: {bad}" : $"Iskanje dela. Naslov: http://{Address()}:{port}   (v oknu SOKOL samo {Address()}{(port == 8098 ? "" : $":{port}")})");
            good &= bad.Length == 0;
            if (Installation.Read() is { Https: > 0 } i) Console.WriteLine("Varna povezava: " + string.Join("  ", i.Names.Select(n => $"https://{n}:{i.Https}")));
        }
        else { Console.WriteLine($"NAPAKA: datoteka {Places.Installed} je poškodovana. Popravi jo ta ukaz: {Me} setup"); good = false; }
        if (j.GetProperty("folders").GetArrayLength() == 0) Console.WriteLine("Mapa še ni izbrana. Izbereš jo na strani, z gumbom Nastavitve.");
        foreach (var f in j.GetProperty("folders").EnumerateArray())
        {
            void Say(string a, string b) => Console.WriteLine($"  {a + ":",-26}{b}");
            Console.WriteLine();
            Console.WriteLine($"{f.GetProperty("path").GetString()}  (kratko ime: {f.GetProperty("name").GetString()})");
            bool listed = f.GetProperty("listed").GetBoolean();
            bool sova = f.GetProperty("sova").GetBoolean();
            Say("datotek", N(f.GetProperty("files").GetInt64()) + (listed ? "" : " do zdaj, prvi seznam še nastaja"));
            Say("od tega risb", N(f.GetProperty("drawings").GetInt64()));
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
        if (folders.Length == 0 && Environment.IsPrivilegedProcess && Settings.Peek() is { Roots.Count: > 0 } chosen) (s.Roots, s.Inside) = (chosen.Roots, chosen.Inside);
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
        if (Installation.Read() is { } i)
        {
            NoHttps(i);
            foreach (var g in i.Grants.ToArray()) TakeBack(i, g);       // while the service is there: the system still knows its name
            i.Save();
        }
        else Console.WriteLine($"Datoteke {Places.Installed} ni ali je poškodovana, zato ne vem, ali je treba kakšno pravico vzeti nazaj.");
        ClosePort();
        if (!OperatingSystem.IsWindows())
        {
            Linux.Remove();
            Directory.Delete(Places.Program, true);            // Linux lets a running program delete its own file
            if (all) foreach (string d in (string[])[Places.Data, Places.Logs, Places.Own]) if (Directory.Exists(d)) Directory.Delete(d, true);
            Console.WriteLine("SOKOL je odstranjen." + (all ? "" : $" Nastavitve so ostale v {Places.Own}, dnevnik v {Places.Logs}."));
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
