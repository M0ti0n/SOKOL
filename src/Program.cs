using System.ComponentModel;
using System.Text;
using Sokol;

const string help = """
    SOKOL pozna imena datotek na tem strežniku: išče po njih, risbe pa sproti sporoča SOVI.

      sokol check       prešteje datoteke v mapi; ničesar ne pošlje (za prvi preizkus)
      sokol setup       namesti, spremeni nastavitve ali posodobi
      sokol status      pokaže, ali vse deluje
      sokol uninstall   odstrani; datotek se ne dotakne
    """;

string command = args.FirstOrDefault("").ToLowerInvariant();

if (command == "service")                                      // started by Windows
{
    Log.Events = true;
    AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Problem($"SOKOL se je nepričakovano končal: {e.ExceptionObject}");
    bool ran = Service.Run(() =>
    {
        var s = Settings.Load(Places.Settings);
        App.Start(s, s.Key.Length > 0 ? Secret.Show(s.Key) : "");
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
    App.Start(Settings.Load(Places.Settings), Environment.GetEnvironmentVariable("SOKOL_KEY") ?? "");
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
        case "setup": return Setup.Install();
        case "status": return Setup.Status();
        case "check": return Setup.Check(args[1..]);
        case "uninstall": return Setup.Uninstall();
        default: Console.WriteLine(help); return command.Length == 0 || command is "help" or "--help" or "-h" or "/?" ? 0 : 2;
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
