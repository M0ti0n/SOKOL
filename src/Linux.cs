using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace Sokol;

/// <summary>What is different on a Linux server: the service (systemd), its account, rights, the firewall, Samba. For Windows the same is in Service.cs and Setup.cs.</summary>
static partial class Linux
{
    public const string Account = "sokol", Program = "/opt/sokol", Data = "/etc/sokol", Logs = "/var/log/sokol", Own = "/var/lib/sokol";
    const string Unit = "/etc/systemd/system/sokol.service", Link = "/usr/local/bin/sokol", Limit = "/etc/sysctl.d/60-sokol.conf", Mark_ = "SOKOL service";
    const int Watches = 524_288;

    // ---- running other programs ---------------------------------------------------------------------------------------

    /// <summary>Runs a program and returns what it wrote. null: there is no such program.</summary>
    static (int Code, string Out, string Err)? Run(params string[] c)
    {
        var p = new ProcessStartInfo(c[0]) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, WorkingDirectory = "/" };
        p.Environment["LC_ALL"] = "C.UTF-8";
        foreach (string a in c[1..]) p.ArgumentList.Add(a);
        try
        {
            using var run = Process.Start(p)!;
            run.StandardInput.Close();
            var err = run.StandardError.ReadToEndAsync();
            string o = run.StandardOutput.ReadToEnd();
            run.WaitForExit();
            return (run.ExitCode, o, err.Result);
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    static bool Good(params string[] c) => Run(c) is (0, _, _);

    /// <summary>What went wrong is shown.</summary>
    static bool Command(string[] c)
    {
        var r = Run(c);
        if (r is (0, _, _)) return true;
        Console.WriteLine("    " + (r == null ? $"Programa {c[0]} ni." : (r.Value.Out + "\n" + r.Value.Err).Trim().Replace("\n", "\n    ")));
        return false;
    }

    static void Must(params string[] c)
    {
        var r = Run(c);
        if (r is (0, _, _)) return;
        throw new SayException($"Ta ukaz ni uspel: {Shown(c)}\n  {(r == null ? "Tega programa ni." : r.Value.Err.Trim().ReplaceLineEndings("\n  "))}");
    }

    static string Shown(string[] c) => string.Join(' ', c.Select(x => x.Length == 0 || x.AsSpan().IndexOfAny(" ()'\"$;&*?") >= 0 ? "'" + x.Replace("'", "'\\''") + "'" : x));

    // ---- the service --------------------------------------------------------------------------------------------------

    /// <summary>Runs until systemd says stop.</summary>
    public static int Serve()
    {
        // Both words are inherited by everything that a service starts, so the number has to be ours.
        if (Environment.GetEnvironmentVariable("INVOCATION_ID") == null || Environment.GetEnvironmentVariable("SYSTEMD_EXEC_PID") is { } id && id != Environment.ProcessId.ToString()) { Console.WriteLine("Ta ukaz uporablja samo systemd. Poskusi: sudo sokol status"); return 1; }
        Log.Console = true;                                    // systemd keeps it (journalctl -u sokol)
        using var end = new ManualResetEventSlim();
        using var a = PosixSignalRegistration.Create(PosixSignal.SIGTERM, x => { x.Cancel = true; end.Set(); });
        using var b = PosixSignalRegistration.Create(PosixSignal.SIGINT, x => { x.Cancel = true; end.Set(); });
        try
        {
            App.Start(Settings.Now());
        }
        catch (Exception e)
        {
            Log.Problem($"SOKOL se ne more zagnati: {e.GetType().Name}: {e.Message}");
            return 1;                                          // systemd starts it again
        }
        Log.Info($"SOKOL {App.Version} teče.");
        end.Wait();
        App.Stop();
        Log.Info("SOKOL se je ustavil.");
        return 0;
    }

    /// <summary>The same numbers as on Windows: 1 stopped, 2 starting, 3 stopping, 4 running. null: there is no such service.</summary>
    public static (uint State, int Pid)? State()
    {
        if (!File.Exists(Unit)) return null;
        var v = (Run("systemctl", "show", "sokol.service", "-p", "ActiveState", "-p", "MainPID")?.Out ?? "").Split('\n').Select(l => l.Split('=', 2)).Where(l => l.Length == 2).ToDictionary(l => l[0], l => l[1]);
        return (v.GetValueOrDefault("ActiveState") switch { "active" => 4, "activating" or "reloading" => 2, "deactivating" => 3, _ => 1u }, int.TryParse(v.GetValueOrDefault("MainPID"), out int pid) ? pid : 0);
    }

    public static void Start()
    {
        Run("systemctl", "reset-failed", "sokol.service");
        if (!Good("systemctl", "start", "sokol.service")) throw new SayException("Storitev se ne zažene. Zakaj, pokaže ta ukaz:\n  sudo journalctl -u sokol -n 30");
    }

    public static void Stop() { if (State() is { State: not 1 }) Must("systemctl", "stop", "sokol.service"); }

    /// <summary>The account can do nothing and cannot sign in. The program sees the whole disk only for reading, and writes only its log and what is chosen on the page.</summary>
    static string UnitText => $"""
        # Made by "sokol setup". Changes here are lost with the next setup; use "systemctl edit sokol" for your own.
        [Unit]
        Description=SOKOL (iskanje datotek)
        After=network.target local-fs.target
        StartLimitIntervalSec=0

        [Service]
        Type=exec
        ExecStart={Places.Exe} service
        User={Account}
        Group={Account}
        Restart=on-failure
        RestartSec=10
        TimeoutStopSec=15
        Environment=DOTNET_EnableDiagnostics=0
        LogsDirectory=sokol
        LogsDirectoryMode=0750
        StateDirectory=sokol
        StateDirectoryMode=0700
        UMask=0027
        Nice=5
        IOSchedulingClass=best-effort
        IOSchedulingPriority=7
        NoNewPrivileges=yes
        CapabilityBoundingSet=
        ProtectSystem=strict
        ProtectHome=read-only
        PrivateTmp=yes
        PrivateDevices=yes
        ProtectKernelTunables=yes
        ProtectKernelModules=yes
        ProtectKernelLogs=yes
        ProtectControlGroups=yes
        ProtectClock=yes
        ProtectHostname=yes
        RestrictAddressFamilies=AF_INET AF_INET6 AF_UNIX AF_NETLINK
        RestrictNamespaces=yes
        RestrictRealtime=yes
        RestrictSUIDSGID=yes
        LockPersonality=yes
        SystemCallArchitectures=native

        [Install]
        WantedBy=multi-user.target

        """;

    static string[]? User(string name) => Run("getent", "passwd", name) is (0, var o, _) ? o.Trim().Split(':') : null;

    static void MakeAccount()
    {
        if (User(Account) is { } u)
        {
            if (u.Length > 4 && u[4].StartsWith(Mark_)) return;
            throw new SayException($"Na tem strežniku je že uporabnik »{Account}«, ki ni od te storitve. SOKOL ga ne uporabi in ne spremeni. Nič ni bilo spremenjeno.");
        }
        Must("useradd", "--system", "--user-group", "--no-create-home", "--home-dir", "/nonexistent", "--shell", "/usr/sbin/nologin", "--comment", Mark_, Account);
    }

    /// <summary>Before anything is changed.</summary>
    public static void CheckSystem()
    {
        if (!Directory.Exists("/run/systemd/system")) throw new SayException("Ta Linux ne uporablja sistema systemd. SOKOL ga potrebuje, da se zažene sam.");
        if (User(Account) is { } u && !(u.Length > 4 && u[4].StartsWith(Mark_))) MakeAccount();      // says why not
    }

    /// <summary>Program, account, folders and the service. The service may read what the setup decided, and writes only its log and its own settings.</summary>
    public static void Copy(string me, bool same)
    {
        MakeAccount();
        Directory.CreateDirectory(Program);
        if (!same)
        {
            string fresh = Places.Exe + ".new";
            File.Copy(me, fresh, true);
            File.SetUnixFileMode(fresh, (UnixFileMode)0b111_101_101);
            Must("chown", "root:root", fresh);
            File.Move(fresh, Places.Exe, true);
        }
        if (!File.Exists(Link) || new FileInfo(Link).LinkTarget is { } to && to != Places.Exe) { File.Delete(Link); File.CreateSymbolicLink(Link, Places.Exe); }
        var data = Directory.CreateDirectory(Data);
        if (data.LinkTarget != null) throw new SayException($"{Data} je povezava na drugo mapo. Izbriši jo in poskusi znova.");
        Must("chown", "root:" + Account, Data);
        File.SetUnixFileMode(Data, (UnixFileMode)0b111_101_000);
        File.WriteAllText(Unit, UnitText, new UTF8Encoding(false));
        MoreWatches();
        Must("systemctl", "daemon-reload");
        Must("systemctl", "enable", "--quiet", "sokol.service");
    }

    /// <summary>Root writes it, the service reads it, nobody else.</summary>
    public static void OnlyService(string file)
    {
        if (User(Account) == null) return;                     // comes with the account
        Must("chown", "root:" + Account, file);
        File.SetUnixFileMode(file, (UnixFileMode)0b110_100_000);
    }

    public static void Remove()
    {
        Run("systemctl", "disable", "--quiet", "sokol.service");
        File.Delete(Unit);
        Run("systemctl", "daemon-reload");
        Run("systemctl", "reset-failed", "sokol.service");
        if (User(Account) is { Length: > 4 } u && u[4].StartsWith(Mark_)) Run("userdel", Account);
        if (new FileInfo(Link).LinkTarget == Places.Exe) File.Delete(Link);
        File.Delete(Limit);
    }

    /// <summary>Linux watches every folder separately and has a limit for all of them together. A server with many orders needs more than some systems allow.</summary>
    static void MoreWatches()
    {
        if (!int.TryParse(File.ReadAllText("/proc/sys/fs/inotify/max_user_watches"), out int now) || now >= Watches) return;
        Console.WriteLine($"Dvigujem mejo za število map, ki jih Linux spremlja: {Setup.N(now)} -> {Setup.N(Watches)} ({Limit}) ...");
        File.WriteAllText(Limit, $"# SOKOL watches the chosen folders.\nfs.inotify.max_user_watches = {Watches}\n");
        if (!Good("sysctl", "-q", "-w", $"fs.inotify.max_user_watches={Watches}")) Console.WriteLine("  Linux tega ne dovoli. Če je map več, SOKOL to napiše v »sudo sokol status«.");
    }

    // ---- folders ------------------------------------------------------------------------------------------------------

    static readonly string[] Useless = ["/proc", "/sys", "/dev", "/run", "/tmp", "/var/tmp"];

    /// <summary>The real path, or null and why it cannot be used.</summary>
    public static string? GoodFolder(string p, List<Root> have, out string why)
    {
        string said = "";
        string? good = Look(p, have, ref said);
        why = said;
        return good;
    }

    static string? Look(string p, List<Root> have, ref string why)
    {
        static string? Bad(string what, out string why) { why = what; return null; }
        if (p.StartsWith("\\\\") || p.StartsWith("//")) return Bad("To je omrežna pot. Vpiši pot, kot jo ima ta strežnik sam, na primer /srv/Narocila", out why);
        if (!p.StartsWith('/')) return Bad("Vnesi celo pot na tem strežniku. Začne se s poševnico, na primer /srv/Narocila", out why);
        p = Path.GetFullPath(p);
        if (File.Exists(p)) return Bad($"{p} je datoteka. Vpiši mapo.", out why);
        if (Mark(p, out bool denied) == null && denied) { foreach (var x in have) if (Under(p, x.Path) || Under(x.Path, p)) return Bad($"Ta mapa se prekriva z mapo {x.Path}.", out why); return p; }     // it can be chosen, and then allowed
        if (!Directory.Exists(p)) return Bad($"Mape {p} ni. Preveri črkovanje; velike in male črke so pomembne.", out why);
        if (Run("realpath", "-e", "--", p) is (0, var real, _) && real.TrimEnd('\n') is { Length: > 0 } r) p = r;
        if (p == "/" || Useless.Any(x => Under(p, x))) return Bad($"{p} pripada sistemu. Vpiši mapo z datotekami.", out why);
        try
        {
            if (new DriveInfo(p).DriveType == DriveType.Network) return Bad("Ta mapa je z drugega računalnika. SOKOL mora teči na strežniku, na katerem so datoteke, sicer ne izve za spremembe.", out why);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        foreach (var x in have) if (Under(p, x.Path) || Under(x.Path, p)) return Bad($"Ta mapa se prekriva z mapo {x.Path}.", out why);
        return p;
    }

    public static bool Under(string p, string top) => p == top || top == "/" || p.StartsWith(top + "/", StringComparison.Ordinal);

    /// <summary>Where one can begin to look for a folder: what is shared, where people usually put files, and everything.</summary>
    public static IEnumerable<(string, string)> Beginnings()
    {
        foreach (var (share, at) in Shares()) if (Directory.Exists(at)) yield return ($"{at}  (v skupni rabi: {share})", at);
        foreach (string d in (string[])["/srv", "/home", "/mnt", "/media", "/data", "/opt"]) if (Directory.Exists(d)) yield return (d, d);
        yield return ("/  (ves strežnik)", "/");
    }

    /// <summary>What Samba shares.</summary>
    static List<(string Share, string Path)> Shares()
    {
        var l = new List<(string, string)>();
        string text = Run("testparm", "-s") is (0, var o, _) ? o : File.Exists("/etc/samba/smb.conf") ? File.ReadAllText("/etc/samba/smb.conf") : "";
        string share = "";
        foreach (string line in text.Split('\n').Select(x => x.Trim()))
        {
            if (line.StartsWith('[') && line.EndsWith(']')) { share = line[1..^1]; continue; }
            int cut = line.IndexOf('=');
            if (cut < 0 || line[0] is '#' or ';' || !line[..cut].Trim().Equals("path", StringComparison.OrdinalIgnoreCase) || share.ToLowerInvariant() is "" or "global" or "homes" or "printers" || share.EndsWith('$')) continue;
            string at = line[(cut + 1)..].Trim().Trim('"');
            if (Run("realpath", "-e", "--", at) is (0, var real, _)) at = real.TrimEnd('\n');
            if (at.StartsWith('/')) l.Add((share, at));
        }
        return l;
    }

    /// <summary>How Windows computers open this folder. The nearest share is the best. Empty: it is not shared. With the number of the server, because Windows computers often do not find a Linux server by its name.</summary>
    public static string ShareOf(string path)
    {
        var (share, at) = Shares().Where(s => Under(path, s.Path)).OrderByDescending(s => s.Path.Length).FirstOrDefault();
        if (share == null) return "";
        string rest = path[at.Length..].Trim('/').Replace('/', '\\');
        return $@"\\{(Address() is { Length: > 0 } a ? a : Environment.MachineName.ToUpperInvariant())}\{share}" + (rest.Length > 0 ? "\\" + rest : "");
    }

    // ---- rights -------------------------------------------------------------------------------------------------------

    // A right that was given: Group is the name of a group, "" for the names in the whole folder (ACL), ":x" for only going through a folder above it, ":r" for the names in one folder only (ACL).
    const string Through = ":x", One = ":r";

    public static bool Needed(Grant g, List<Root> roots) => roots.Any(r => Under(r.Path, g.Path));

    /// <summary>"find" really asks the system. "test" of newer Ubuntus (26.04) only looks at the old kind of rights and does not know ACLs.</summary>
    static bool May(string how, string path) => Run("runuser", "-u", Account, "--", "find", path, "-maxdepth", "0", how, "-print") is (0, { Length: > 0 }, _);

    /// <summary>The first folder on the way that stops the service. null: nothing does.</summary>
    static string? Stopper(string path)
    {
        for (int i = path.IndexOf('/', 1); i > 0; i = path.IndexOf('/', i + 1)) if (!May("-executable", path[..i])) return path[..i];
        return May("-executable", path) && May("-readable", path) ? null : path;
    }

    static string[] GiveCommand(Grant g) => g.Group switch
    {
        Through => ["setfacl", "-m", $"u:{Account}:--x", g.Path],
        One => ["setfacl", "-m", $"u:{Account}:r-x", g.Path],
        "" => ["find", g.Path, "-type", "d", "-exec", "setfacl", "-m", $"u:{Account}:r-x,d:u:{Account}:r-x", "{}", "+"],
        _ => ["usermod", "-aG", g.Group, Account],
    };

    /// <summary>Gives the service what is missing for one folder, after asking. Says whether the service has to begin anew: a group counts only from its next start.</summary>
    public static bool Allow(string path, Installation i, out bool again)
    {
        again = false;
        bool Give(Grant g, ref bool again)
        {
            if (!Command(GiveCommand(g))) { Console.WriteLine("  Ni uspelo. Zgoraj piše, zakaj."); return false; }
            if (!i.Grants.Contains(g)) i.Grants.Add(g);
            i.Save();
            again |= g.Group is not ("" or Through or One);
            return true;
        }
        for (int n = 0; n < 20 && Stopper(path) is { } at; n++)
        {
            if (Choose(at, at == path) is not { } g || !Give(g, ref again)) return false;
            if (Stopper(path) == at) { Console.WriteLine($"  Ukaz je uspel, a storitev v mapo {at} še vedno ne sme."); return false; }
        }
        Console.WriteLine("Preverjam podmape ...");
        int closed = (Run("runuser", "-u", Account, "--", "find", path, "-type", "d", "(", "!", "-readable", "-o", "!", "-executable", ")", "-prune", "-print")?.Out ?? "").Count(c => c == '\n');
        if (closed == 0) return true;
        Console.WriteLine($"  Podmap, ki jih storitev ne sme gledati: {Setup.N(closed)}. Njihovih datotek SOKOL ne pozna. Če so zaprte namenoma, naj ostanejo: imena bi potem videli vsi v omrežju.");
        if (Run("setfacl", "--version") == null) { NoAcl(); return true; }
        var all = new Grant(path, "");
        Console.WriteLine("  Ta ukaz storitvi dovoli gledati imena v vseh podmapah. Pri novih datotekah bi storitev smela brati tudi vsebino, a SOKOL datotek nikoli ne odpre:");
        Console.WriteLine("    " + Shown(GiveCommand(all)));
        if (Ask.Yes("  Ga izvedem?")) Give(all, ref again);
        return true;
    }

    static void NoAcl() => Console.WriteLine("  Natančnejšo pravico omogoči paket »acl«. Namesti ga (sudo apt install acl) in zaženi ta ukaz še enkrat.");

    static Grant? Choose(string at, bool self)
    {
        string group = "";
        var mode = File.GetUnixFileMode(at);
        if (mode.HasFlag(UnixFileMode.GroupExecute) && (!self || mode.HasFlag(UnixFileMode.GroupRead)) && Run("stat", "-c", "%G", at) is (0, var o, _) && o.Trim() is not ("root" or "UNKNOWN" or "sudo" or "adm" or "")) group = o.Trim();
        bool acl = Run("setfacl", "--version") != null;
        var ways = new List<(string, Grant)>();
        if (acl) ways.Add((self ? $"Ta ukaz storitvi dovoli gledati imena v mapi {at}:" : $"Ta ukaz storitvi dovoli samo pot skozi mapo {at}. Kaj je v njej, ne vidi:", new(at, self ? One : Through)));
        if (group.Length > 0) ways.Add(($"Skupina »{group}« v mapo {at} že sme. Ta ukaz storitev doda v skupino; v mapi se nič ne spremeni:", new(at, group)));
        foreach (var (why, g) in ways)
        {
            Console.WriteLine("  " + why);
            Console.WriteLine("    " + Shown(GiveCommand(g)));
            if (Ask.Yes("  Ga izvedem?", true)) return g;
        }
        if (!acl) NoAcl();
        return null;
    }

    public static bool TakeBack(Grant g)
    {
        if (g.Group is not ("" or Through or One)) return Command(["gpasswd", "-d", Account, g.Group]);
        if (g.Group is Through or One) return Command(["setfacl", "-x", "u:" + Account, g.Path]);
        // New files have taken the right over from their folder, so it is taken from everything.
        return Command(["setfacl", "-R", "-x", "u:" + Account, g.Path]) & Command(["find", g.Path, "-type", "d", "-exec", "setfacl", "-x", "d:u:" + Account, "{}", "+"]);
    }

    public static string TakeShown(Grant g) => Shown(g.Group is "" ? ["setfacl", "-R", "-x", "u:" + Account, g.Path] : g.Group is Through or One ? ["setfacl", "-x", "u:" + Account, g.Path] : ["gpasswd", "-d", Account, g.Group]);

    // ---- the network --------------------------------------------------------------------------------------------------

    static readonly string[] Nets = ["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16"];

    static bool Ufw => Run("ufw", "status") is (0, var o, _) && o.Contains("Status: active");

    static bool Script(params (string, string)[] with)
    {
        using var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("https.sh")!;
        var p = new ProcessStartInfo("bash") { UseShellExecute = false, RedirectStandardInput = true, WorkingDirectory = "/" };
        p.ArgumentList.Add("-s");
        foreach (var (n, v) in with) p.Environment[n] = v;
        using var run = Process.Start(p)!;
        s.CopyTo(run.StandardInput.BaseStream);
        run.StandardInput.Close();
        run.WaitForExit();
        return run.ExitCode == 0;
    }

    /// <summary>https through Caddy, as the other apps of the family (src/https.sh). What goes wrong is on the screen, and then nothing has changed.</summary>
    public static bool Https(int port, int https, string[] names) => Script(("PORT", port.ToString()), ("HTTPS_PORT", https.ToString()), ("NAMES", string.Join(' ', names)), ("CA_OUT", Places.Ca));

    public static void NoHttps() => Script(("HTTPS_OFF", "1"));

    public static void OpenPort(int[] ports)
    {
        ClosePort();
        if (ports[0] == 0) return;
        if (Ufw)
        {
            Console.WriteLine($"Odpiram vrata {string.Join(" in ", ports)} za omrežje podjetja (požarni zid ufw, pravilo »SOKOL«) ...");
            foreach (int port in ports) foreach (string n in Nets) Command(["ufw", "allow", "proto", "tcp", "from", n, "to", "any", "port", port.ToString(), "comment", "SOKOL"]);
        }
        else if (Run("firewall-cmd", "--state") is (0, _, _))
            Console.WriteLine($"Ta strežnik ima požarni zid firewalld. SOKOL ga ne spreminja. Če drugi računalniki SOKOLA ne najdejo, odpri vrata s tema ukazoma:\n  sudo firewall-cmd --permanent --add-port={ports[0]}/tcp\n  sudo firewall-cmd --reload");
    }

    public static void ClosePort()
    {
        foreach (string line in (Run("ufw", "show", "added") is (0, var o, _) ? o : "").Split('\n'))
        {
            if (!line.StartsWith("ufw allow ") || !line.TrimEnd().EndsWith("comment 'SOKOL'")) continue;
            Run(["ufw", "delete", .. line[4..line.LastIndexOf(" comment ", StringComparison.Ordinal)].Split(' ', StringSplitOptions.RemoveEmptyEntries)]);
        }
    }

    /// <summary>The number of this server in the network: Windows computers often do not find a Linux server by its name.</summary>
    public static string Address()
    {
        var l = new List<string>();
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                var p = n.GetIPProperties();
                if (n.OperationalStatus is not (OperationalStatus.Up or OperationalStatus.Unknown) || !p.GatewayAddresses.Any(x => x.Address.AddressFamily == AddressFamily.InterNetwork)) continue;
                l.AddRange(p.UnicastAddresses.Where(x => x.Address.AddressFamily == AddressFamily.InterNetwork).Select(x => x.Address.ToString()));
            }
        }
        catch (Exception e) when (e is NetworkInformationException or IOException or PlatformNotSupportedException) { }
        return l.FirstOrDefault("");
    }

    static (long At, (IPAddress, int)[] Nets) own = (long.MinValue, []);

    /// <summary>
    /// Whether this address is in a local network. On Windows the rule for the firewall does this; many Linux servers have no firewall, so here the program itself refuses all others.
    /// </summary>
    public static bool Near(IPAddress? a)
    {
        if (a == null) return false;
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a) || a.IsIPv6LinkLocal || a.IsIPv6UniqueLocal) return true;
        if (a.AddressFamily == AddressFamily.InterNetwork)
        {
            Span<byte> b = stackalloc byte[4];
            a.TryWriteBytes(b, out _);
            if (b[0] == 10 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254) return true;
        }
        var known = own;
        if (known.At == long.MinValue || Environment.TickCount64 - known.At > 60_000)
        {
            try { known.Nets = [.. NetworkInterface.GetAllNetworkInterfaces().SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(x => (x.Address, x.PrefixLength))]; }
            catch (Exception e) when (e is NetworkInformationException or IOException or PlatformNotSupportedException) { }
            known.At = Environment.TickCount64;
            own = known;
        }
        foreach (var (mine, bits) in known.Nets) if (mine.AddressFamily == a.AddressFamily && bits > 0 && Same(mine, a, bits)) return true;
        return false;
    }

    static bool Same(IPAddress a, IPAddress b, int bits)
    {
        byte[] x = a.GetAddressBytes(), y = b.GetAddressBytes();
        for (int i = 0; i < x.Length && bits > 0; i++, bits -= 8)
        {
            int mask = bits >= 8 ? 0xFF : 0xFF << (8 - bits) & 0xFF;
            if ((x[i] & mask) != (y[i] & mask)) return false;
        }
        return true;
    }

    // ---- the disk -----------------------------------------------------------------------------------------------------

    /// <summary>Disk and number of a folder; "statx" has the same form on every processor.</summary>
    public static unsafe (ulong, ulong)? Mark(string path, out bool denied)
    {
        byte* b = stackalloc byte[256];
        new Span<byte>(b, 256).Clear();
        bool ok = statx(-100, path, 0, 0x101, b) == 0;         // type and inode
        denied = !ok && Marshal.GetLastPInvokeError() == 13;
        if (!ok || (*(ushort*)(b + 28) & 0xF000) != 0x4000) return null;
        return ((ulong)*(uint*)(b + 136) << 32 | *(uint*)(b + 140), *(ulong*)(b + 32));
    }

    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int statx(int dir, string path, int flags, uint mask, byte* to);
}
