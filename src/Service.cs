using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace Sokol;

/// <summary>The program as a Windows service, straight on Windows' own functions, so that an unexpected end really counts as a failure.</summary>
static unsafe partial class Service
{
    public const string Name = "Sokol";
    const int Stopped = 1, StartPending = 2, StopPending = 3, Running = 4;
    static readonly ManualResetEventSlim end = new(false);
    static nint handle;
    static Action start = () => { };

    /// <summary>Runs until Windows says stop. Returns false when it was not started by Windows as a service.</summary>
    public static bool Run(Action begin)
    {
        start = begin;
        fixed (char* name = Name)
        {
            TableEntry* t = stackalloc TableEntry[2];
            t[0] = new() { Name = name, Main = &ServiceMain };
            t[1] = default;
            return StartServiceCtrlDispatcherW(t);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void ServiceMain(uint argc, char** argv)
    {
        fixed (char* name = Name) handle = RegisterServiceCtrlHandlerExW(name, &Control, 0);
        Tell(StartPending, 30_000);
        try
        {
            start();
        }
        catch (Exception e)
        {
            Log.Problem($"SOKOL se ne more zagnati: {e.GetType().Name}: {e.Message}");
            Tell(Stopped, 0, 1);                               // an error: Windows starts it again after a minute
            Environment.Exit(1);
        }
        Tell(Running, 0);
        end.Wait();
        Tell(StopPending, 10_000);
        App.Stop();
        Log.Mile("SOKOL se je ustavil.");
        Tell(Stopped, 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static uint Control(uint what, uint type, void* data, void* context)
    {
        if (what is 1 or 5) { Tell(StopPending, 10_000); end.Set(); return 0; }    // stop, shutdown
        return what == 4 ? 0u : 120u;                          // "are you there"; everything else is not known
    }

    static void Tell(int state, uint hint, uint error = 0)
    {
        var s = new Status { Type = 0x10, State = (uint)state, Accepts = state == Running ? 5u : 0u, Exit = error == 0 ? 0 : 1066u, Specific = error, Hint = hint, CheckPoint = hint > 0 ? 1u : 0u };
        SetServiceStatus(handle, &s);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TableEntry { public char* Name; public delegate* unmanaged[Stdcall]<uint, char**, void> Main; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Status { public uint Type, State, Accepts, Exit, Specific, CheckPoint, Hint, Pid, Flags; }

    [LibraryImport("advapi32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool StartServiceCtrlDispatcherW(TableEntry* table);

    [LibraryImport("advapi32")]
    private static partial nint RegisterServiceCtrlHandlerExW(char* name, delegate* unmanaged[Stdcall]<uint, uint, void*, void*, uint> handler, nint context);

    [LibraryImport("advapi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetServiceStatus(nint handle, Status* s);
}

/// <summary>The service seen from outside: install, start, stop, remove.</summary>
static unsafe partial class Scm
{
    public static string Account => OperatingSystem.IsWindows() ? @"NT SERVICE\" + Service.Name : Linux.Account;

    /// <summary>The identity of the service's own account. Windows makes it from the name, so it is known before the service exists.</summary>
    public static readonly Lazy<SecurityIdentifier> Sid = new(() =>
    {
        byte[] h = SHA1.HashData(Encoding.Unicode.GetBytes(Service.Name.ToUpperInvariant()));
        return new("S-1-5-80-" + string.Join('-', Enumerable.Range(0, 5).Select(i => BitConverter.ToUInt32(h, i * 4))));
    });

    static T With<T>(uint access, Func<nint, T> work, Func<T>? missing = null)
    {
        nint m = OpenSCManagerW(null, null, 1 | 2);
        if (m == 0) throw new Win32Exception();
        try
        {
            nint s = OpenServiceW(m, Service.Name, access);
            if (s == 0)
            {
                int e = Marshal.GetLastPInvokeError();
                if (e == 1060 && missing != null) return missing();
                throw new Win32Exception(e);
            }
            try { return work(s); } finally { CloseServiceHandle(s); }
        }
        finally { CloseServiceHandle(m); }
    }

    static void Must(bool ok) { if (!ok) throw new Win32Exception(); }

    /// <summary>null: there is no such service.</summary>
    public static (uint State, int Pid)? State() => !OperatingSystem.IsWindows() ? Linux.State() : With<(uint, int)?>(4, s =>
    {
        Service.Status st;
        uint need;
        Must(QueryServiceStatusEx(s, 0, &st, (uint)sizeof(Service.Status), &need));
        return (st.State, (int)st.Pid);
    }, () => null);

    /// <summary>Installs the service, or brings an existing one to the same settings.</summary>
    public static void Install()
    {
        string command = $"\"{Places.Exe}\" service";
        const string shown = "SOKOL (seznam risb za SOVO)";
        if (State() == null)
        {
            nint m = OpenSCManagerW(null, null, 1 | 2);
            if (m == 0) throw new Win32Exception();
            try
            {
                nint s = CreateServiceW(m, Service.Name, shown, 0xF01FF, 0x10, 2, 1, command, null, 0, null, Account, null);
                if (s == 0) throw new Win32Exception();
                CloseServiceHandle(s);
            }
            finally { CloseServiceHandle(m); }
        }
        With(0xF01FF, s =>
        {
            Must(ChangeServiceConfigW(s, 0x10, 2, 1, command, null, 0, null, Account, null, shown));    // own process, automatic
            fixed (char* text = "Pozna imena risb v izbranih mapah in jih sproti sporoča SOVI. Datotek ne odpira.")
            {
                nint d = (nint)text;
                Must(ChangeServiceConfig2W(s, 1, &d));
            }
            // After every failure again after one minute, without an end.
            uint* actions = stackalloc uint[] { 1, 60_000, 1, 60_000, 1, 60_000 };
            var f = new Failure { Reset = 86_400, Count = 3, Actions = actions };
            Must(ChangeServiceConfig2W(s, 2, &f));
            uint flag = 1;                                     // an end with an error code is a failure too
            Must(ChangeServiceConfig2W(s, 4, &flag));
            fixed (char* only = "SeChangeNotifyPrivilege\0")   // the least that Windows allows
            {
                nint p = (nint)only;
                Must(ChangeServiceConfig2W(s, 6, &p));
            }
            return 0;
        });
    }

    public static void Start()
    {
        if (!OperatingSystem.IsWindows()) { Linux.Start(); return; }
        With(0x14, s =>
        {
            if (!StartServiceW(s, 0, 0) && Marshal.GetLastPInvokeError() is var e and not 1056) throw new Win32Exception(e);
            return 0;
        });
    }

    /// <summary>Stops the service and waits until its process is gone, so that its file can be replaced.</summary>
    public static void Stop()
    {
        if (!OperatingSystem.IsWindows()) { Linux.Stop(); return; }
        if (State() is not { } was) return;
        System.Diagnostics.Process? p = null;
        try { if (was.Pid != 0) p = System.Diagnostics.Process.GetProcessById(was.Pid); } catch (ArgumentException) { }
        // A service that is just starting takes no commands (1061, 1052), so it is asked again and again. 1062: it does not run.
        for (int i = 0; i < 300 && State() is { State: not 1 }; i++)
        {
            With(0x24, s =>
            {
                Service.Status st;
                if (!ControlService(s, 1, &st) && Marshal.GetLastPInvokeError() is var e and not (1062 or 1061 or 1052)) throw new Win32Exception(e);
                return 0;
            });
            Thread.Sleep(100);
        }
        if (State() is { State: not 1 } || p != null && !p.WaitForExit(15_000)) throw new TimeoutException("Storitev se ne ustavi.");
    }

    public static void Delete()
    {
        With(0x10000, s => { Must(DeleteService(s)); return 0; }, () => 0);
        for (int i = 0; i < 100 && State() != null; i++) Thread.Sleep(100);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Failure { public uint Reset; public char* Reboot, Command; public uint Count; public uint* Actions; }

    [LibraryImport("advapi32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenSCManagerW(string? machine, string? database, uint access);

    [LibraryImport("advapi32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenServiceW(nint m, string name, uint access);

    [LibraryImport("advapi32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateServiceW(nint m, string name, string shown, uint access, uint type, uint start, uint error, string path, string? group, nint tag, string? needs, string account, string? password);

    [LibraryImport("advapi32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeServiceConfigW(nint s, uint type, uint start, uint error, string path, string? group, nint tag, string? needs, string account, string? password, string shown);

    [LibraryImport("advapi32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeServiceConfig2W(nint s, uint what, void* info);

    [LibraryImport("advapi32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryServiceStatusEx(nint s, int level, Service.Status* st, uint size, uint* need);

    [LibraryImport("advapi32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool StartServiceW(nint s, uint argc, nint argv);

    [LibraryImport("advapi32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ControlService(nint s, uint what, Service.Status* st);

    [LibraryImport("advapi32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteService(nint s);

    [LibraryImport("advapi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(nint h);
}

/// <summary>Windows' own log (Event Viewer, "Application").</summary>
static unsafe partial class EventLog
{
    const string Key = @"SYSTEM\CurrentControlSet\Services\EventLog\Application\" + Service.Name;

    public static void Register()
    {
        using var k = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(Key);
        // A file that is on every Windows and has the message "%1": otherwise the log would complain that the description is missing.
        k.SetValue("EventMessageFile", @"%SystemRoot%\System32\EventCreate.exe", Microsoft.Win32.RegistryValueKind.ExpandString);
        k.SetValue("TypesSupported", 7, Microsoft.Win32.RegistryValueKind.DWord);
    }

    public static void Unregister() => Microsoft.Win32.Registry.LocalMachine.DeleteSubKeyTree(Key, false);

    /// <summary>type: 4 a notice, 2 a warning, 1 an error.</summary>
    public static void Write(ushort type, string text)
    {
        if (!OperatingSystem.IsWindows()) return;
        nint h = RegisterEventSourceW(null, Service.Name);
        if (h == 0) return;
        fixed (char* t = text)
        {
            char* one = t;
            ReportEventW(h, type, 0, 1, 0, 1, 0, &one, 0);
        }
        DeregisterEventSource(h);
    }

    [LibraryImport("advapi32", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint RegisterEventSourceW(string? server, string source);

    [LibraryImport("advapi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReportEventW(nint h, ushort type, ushort category, uint id, nint user, ushort strings, uint size, char** text, nint data);

    [LibraryImport("advapi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeregisterEventSource(nint h);
}
