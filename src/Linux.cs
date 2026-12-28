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
    public const string Account = "sokol", Program = "/opt/sokol", Data = "/etc/sokol", Logs = "/var/log/sokol";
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
            var s = Settings.Load(Places.Settings);
            App.Start(s, s.Key.Length > 0 ? Secret.Show(s.Key) : "");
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

    /// <summary>The account can do nothing and cannot sign in. The program sees the whole disk only for reading, and writes only its log.</summary>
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

    /// <summary>Program, account, folders and the service. The service may read the settings and write only its log.</summary>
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

    /// <summary>The settings hold the key: root writes them, the service reads them, nobody else.</summary>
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

    /// <summary>The real path, or null after saying why it cannot be used.</summary>
    public static string? GoodFolder(string p, List<Root> have)
    {
        string? Bad(string why) { Console.WriteLine("  " + why); return null; }
        if (p.StartsWith("\\\\") || p.StartsWith("//")) return Bad("To je omrežna pot. Vpiši pot, kot jo ima ta strežnik sam, na primer /srv/Narocila");
        if (!p.StartsWith('/')) return Bad("Vnesi celo pot na tem strežniku. Začne se s poševnico, na primer /srv/Narocila");
        p = Path.GetFullPath(p);
        if (File.Exists(p)) return Bad($"{p} je datoteka. Vpiši mapo.");
        if (!Directory.Exists(p)) return Bad($"Mape {p} ni. Preveri črkovanje; velike in male črke so pomembne.");
        if (Run("realpath", "-e", "--", p) is (0, var real, _) && real.TrimEnd('\n') is { Length: > 0 } r) p = r;
        if (p == "/" || Useless.Any(x => Under(p, x))) return Bad($"{p} pripada sistemu. Vpiši mapo z datotekami.");
        try
        {
            if (new DriveInfo(p).DriveType == DriveType.Network) return Bad("Ta mapa je z drugega računalnika. SOKOL mora teči na strežniku, na katerem so datoteke, sicer ne izve za spremembe.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        foreach (var x in have) if (Under(p, x.Path) || Under(x.Path, p)) return Bad($"Ta mapa se prekriva z mapo {x.Path}.");
        return p;
    }

    static bool Under(string p, string top) => p == top || top == "/" || p.StartsWith(top + "/", StringComparison.Ordinal);

    /// <summary>How Windows computers open this folder, from the shares of Samba. The nearest one is the best. Empty: it is not shared.</summary>
    public static string ShareOf(string path)
    {
        string text = Run("testparm", "-s") is (0, var o, _) ? o : File.Exists("/etc/samba/smb.conf") ? File.ReadAllText("/etc/samba/smb.conf") : "";
        string best = "", share = "";
        int length = 0;
        foreach (string line in text.Split('\n').Select(x => x.Trim()))
        {
            if (line.StartsWith('[') && line.EndsWith(']')) { share = line[1..^1]; continue; }
            int cut = line.IndexOf('=');
            if (cut < 0 || line[0] is '#' or ';' || !line[..cut].Trim().Equals("path", StringComparison.OrdinalIgnoreCase) || share.ToLowerInvariant() is "" or "global" or "homes" or "printers" || share.EndsWith('$')) continue;
            string at = line[(cut + 1)..].Trim().Trim('"');
            if (Run("realpath", "-e", "--", at) is (0, var real, _)) at = real.TrimEnd('\n');
            if (at.Length <= length || !at.StartsWith('/') || !Under(path, at)) continue;
            string rest = path[at.Length..].Trim('/').Replace('/', '\\');
            (best, length) = ($@"\\{Environment.MachineName.ToUpperInvariant()}\{share}" + (rest.Length > 0 ? "\\" + rest : ""), at.Length);
        }
        return best;
    }

    // ---- rights -------------------------------------------------------------------------------------------------------

    // A right that was given: Group is the name of a group, "" for the names in the whole folder (ACL), ":x" for only going through a folder above it (ACL).
    const string Through = ":x";

    public static bool Needed(Grant g, List<Root> roots) => roots.Any(r => Under(r.Path, g.Path));

    static bool May(string how, string path) => Good("runuser", "-u", Account, "--", "test", how, path);

    /// <summary>The first folder on the way that stops the service. null: nothing does.</summary>
    static string? Stopper(string path)
    {
        for (int i = path.IndexOf('/', 1); i > 0; i = path.IndexOf('/', i + 1)) if (!May("-x", path[..i])) return path[..i];
        return May("-x", path) && May("-r", path) ? null : path;
    }

    static string[] GiveCommand(Grant g) => g.Group switch
    {
        Through => ["setfacl", "-m", $"u:{Account}:--x", g.Path],
        "" => ["find", g.Path, "-type", "d", "-exec", "setfacl", "-m", $"u:{Account}:r-x,d:u:{Account}:r-x", "{}", "+"],
        _ => ["usermod", "-aG", g.Group, Account],
    };

    /// <summary>Asks for what is missing and gives it. The service must be stopped; it gets the rights of its account when it starts.</summary>
    public static bool Allow(Root r, Settings s)
    {
        for (int i = 0; i < 20 && Stopper(r.Path) is { } at; i++)
        {
            var g = Choose(at, at == r.Path);
            if (g == null) return false;
            if (!Command(GiveCommand(g.Value))) { Console.WriteLine("  Ni uspelo. Zgoraj piše, zakaj."); return false; }
            s.Grants.Add(g.Value);
            s.Save(Places.Settings);
            if (Stopper(r.Path) == at) { Console.WriteLine($"  Ukaz je uspel, a storitev v mapo {at} še vedno ne sme."); return false; }
        }
        return true;
    }

    static Grant? Choose(string at, bool self)
    {
        string group = "";
        var mode = File.GetUnixFileMode(at);
        if (mode.HasFlag(UnixFileMode.GroupExecute) && (!self || mode.HasFlag(UnixFileMode.GroupRead)) && Run("stat", "-c", "%G", at) is (0, var o, _) && o.Trim() is not ("root" or "UNKNOWN" or "sudo" or "adm" or "")) group = o.Trim();
        bool acl = Run("setfacl", "--version") != null;
        var ways = new List<(string, Grant)>();
        if (!self && acl) ways.Add(($"Ta ukaz storitvi dovoli samo pot skozi mapo {at}. Kaj je v njej, ne vidi:", new(at, Through)));
        if (group.Length > 0) ways.Add(($"Skupina »{group}« v mapo {at} že sme. Ta ukaz storitev doda v skupino; v mapi se nič ne spremeni:", new(at, group)));
        if (self && acl) ways.Add(("Ta ukaz storitvi dovoli gledati imena v tej mapi in njenih podmapah. Pri novih datotekah bi storitev smela brati tudi vsebino, a SOKOL datotek nikoli ne odpre:", new(at, "")));
        foreach (var (why, g) in ways)
        {
            Console.WriteLine("  " + why);
            Console.WriteLine("    " + Shown(GiveCommand(g)));
            if (Ask.Yes("  Ga izvedem?")) return g;
        }
        if (!acl) Console.WriteLine("  Natančnejšo pravico omogoči paket »acl«. Namesti ga (sudo apt install acl) in zaženi setup še enkrat.");
        return null;
    }

    public static bool TakeBack(Grant g)
    {
        if (g.Group is not ("" or Through)) return Command(["gpasswd", "-d", Account, g.Group]);
        if (g.Group == Through) return Command(["setfacl", "-x", "u:" + Account, g.Path]);
        // New files have taken the right over from their folder, so it is taken from everything.
        return Command(["setfacl", "-R", "-x", "u:" + Account, g.Path]) & Command(["find", g.Path, "-type", "d", "-exec", "setfacl", "-x", "d:u:" + Account, "{}", "+"]);
    }

    public static string TakeShown(Grant g) => Shown(g.Group is "" ? ["setfacl", "-R", "-x", "u:" + Account, g.Path] : g.Group == Through ? ["setfacl", "-x", "u:" + Account, g.Path] : ["gpasswd", "-d", Account, g.Group]);

    // ---- the network --------------------------------------------------------------------------------------------------

    static readonly string[] Nets = ["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16"];

    static bool Ufw => Run("ufw", "status") is (0, var o, _) && o.Contains("Status: active");

    public static void OpenPort(int port)
    {
        ClosePort();
        if (port == 0) return;
        if (Ufw)
        {
            Console.WriteLine($"Odpiram vrata {port} za omrežje podjetja (požarni zid ufw, pravilo »SOKOL«) ...");
            foreach (string n in Nets) Command(["ufw", "allow", "proto", "tcp", "from", n, "to", "any", "port", port.ToString(), "comment", "SOKOL"]);
        }
        else if (Run("firewall-cmd", "--state") is (0, _, _))
            Console.WriteLine($"Ta strežnik ima požarni zid firewalld. SOKOL ga ne spreminja. Če drugi računalniki SOKOLA ne najdejo, odpri vrata s tema ukazoma:\n  sudo firewall-cmd --permanent --add-port={port}/tcp\n  sudo firewall-cmd --reload");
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
