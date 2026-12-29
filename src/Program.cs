using System.ComponentModel;
using System.Text;
using Sokol;

const string help = """
    SOKOL pozna imena datotek na tem strežniku: išče po njih, risbe pa sproti sporoča SOVI.

      sokol check       prešteje datoteke v mapi; ničesar ne pošlje (za prvi preizkus)
      sokol setup       namesti ali posodobi; vse drugo nastaviš na strani v brskalniku
      sokol status      pokaže, ali vse deluje, in naslov strani
      sokol allow       dovoli gledati mapo, ki je storitev ne sme videti
      sokol https       varna povezava s certifikatom, kot pri drugih programih
      sokol password    nova koda, če je kdo pozabil geslo za nastavitve
      sokol uninstall   odstrani; datotek se ne dotakne
    """;

string command = args.FirstOrDefault("").ToLowerInvariant();

if (command == "service" && !OperatingSystem.IsWindows()) return Linux.Serve();

if (command == "service")                                      // started by Windows
{
    Log.Events = true;
    AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Problem($"SOKOL se je nepričakovano končal: {e.ExceptionObject}");
    bool ran = Service.Run(() =>
    {
        App.Start(Settings.Now());
        Log.Mile($"SOKOL {App.Version} teče.");
    });
    if (!ran) Console.WriteLine("Ta ukaz uporablja samo Windows. Poskusi: sokol status");
    return ran ? 0 : 1;
}

if (command == "console" && args.Length == 2)                  // for the tests only: the same without a service, from a folder with settings
{
    Places.Data = Path.GetFullPath(args[1]);
    Directory.CreateDirectory(Places.Logs);
    Log.Console = true;
    using var end = new ManualResetEventSlim();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; end.Set(); };
    App.Start(Settings.Now());
    end.Wait();
    App.Stop();
    return 0;
}

// č, š and ž must be right on the screen and in typed folder names, whatever language the server has.
Encoding before = Console.OutputEncoding;
try
{
    Console.OutputEncoding = new UTF8Encoding(false);
    if (Console.IsInputRedirected) Console.InputEncoding = new UTF8Encoding(false);
    else if (OperatingSystem.IsWindows()) Console.InputEncoding = Encoding.Unicode;
}
catch (IOException) { }                                        // no console at all

try
{
    switch (command)
    {
        case "setup": return Setup.Install(args[1..]);
        case "allow": return Setup.Allow(args[1..]);
        case "https": return Setup.Https(args[1..]);
        case "password": return Setup.Password();
        case "status": return Setup.Status();
        case "check": return Setup.Check(args[1..]);
        case "uninstall": return Setup.Uninstall();
        default:
            if (command.Length > 0 && command is not ("help" or "--help" or "-h" or "/?" or "pomoč"))
                Console.WriteLine($"Ukaza »{args[0]}« ni." + (Guess(args) is { } meant ? $" Misliš »sokol {meant}«?" : "") + "\n");
            Console.WriteLine(help); return command.Length == 0 || command is "help" or "--help" or "-h" or "/?" or "pomoč" ? 0 : 2;
    }
}
catch (SayException e) { Console.WriteLine(e.Message); return 1; }
catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException or TimeoutException)
{
    Console.WriteLine($"Ni uspelo: {e.Message}");
    Console.WriteLine("Poskusi še enkrat. Če se ponovi, pošlji to sporočilo tistemu, ki SOKOLA vzdržuje.");
    return 1;
}
finally
{
    try { Console.OutputEncoding = before; } catch (IOException) { }
}

// Which command somebody meant: a typing mistake, an English or a Slovenian word for it, or "sokol" typed twice.
static string? Guess(string[] args)
{
    string typed = args[0].TrimStart('-', '/').ToLowerInvariant();
    if (typed is "sokol" or "sokol.exe" && args.Length > 1) return args[1].ToLowerInvariant() is "setup" or "status" or "check" or "allow" or "https" or "password" or "uninstall" ? args[1].ToLowerInvariant() : null;
    (string, string)[] words = [("setup", "setup"), ("install", "setup"), ("update", "setup"), ("namesti", "setup"), ("posodobi", "setup"), ("allow", "allow"), ("dovoli", "allow"), ("https", "https"), ("certifikat", "https"), ("password", "password"), ("geslo", "password"), ("koda", "password"), ("status", "status"), ("stanje", "status"),
        ("check", "check"), ("preveri", "check"), ("uninstall", "uninstall"), ("remove", "uninstall"), ("odstrani", "uninstall")];
    var (word, meant) = words.MinBy(x => Far(typed, x.Item1));
    return Far(typed, word) <= (word.Length > 5 ? 2 : 1) ? meant : null;

    // how many letters are wrong, missing or too many; two that changed places count as two
    static int Far(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int left = row[0]++;
            for (int j = 1; j <= b.Length; j++) (left, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, left + (a[i - 1] == b[j - 1] ? 0 : 1)));
        }
        return row[b.Length];
    }
}
