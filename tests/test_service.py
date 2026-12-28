"""Tests 11, 12 and 13 of docs/PLAN.md on a real Windows: setup, the service, updating, uninstall. Needs an administrator.

It installs and removes the service "Sokol", so it must never run on a server where SOKOL is really used."""
import faulthandler, hashlib, json, os, pathlib, re, shutil, subprocess, sys, time, unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from console import Screen
from helper import EXE, ask, expected, remove, same, until, write
from sova import Sova

KEY = "sova_Zelo-Skrivno-9f3b1c7e"
TOP = "C:\\Preizkus risb"
PROGRAM, DATA = "C:\\Program Files\\Sokol", "C:\\ProgramData\\Sokol"
INSTALLED = PROGRAM + "\\sokol.exe"
SID = "S-1-5-80-"
CLEAN = {k: v for k, v in os.environ.items() if k.upper() != "PSMODULEPATH"}     # started from PowerShell 7, the older one would not find its own commands


def cmd(*a, ok=True):
    r = subprocess.run(a, capture_output=True, stdin=subprocess.DEVNULL, timeout=120, env=CLEAN)
    t = r.stdout.decode("utf-8", "replace") + r.stderr.decode("utf-8", "replace")
    if ok and r.returncode:
        raise AssertionError(f"{a} -> {r.returncode}: {t}")
    return t


def sokol(exe, *a, lines=(), code=0):
    r = subprocess.run([exe, *a], input="".join(x + "\n" for x in lines).encode(), capture_output=True, timeout=400)
    t = r.stdout.decode("utf-8") + r.stderr.decode("utf-8")
    print("    | " + t.strip().replace("\r", "").replace("\n", "\n    | "))
    assert KEY not in t, "the key is on the screen"
    assert code is None or r.returncode == code, f"{a} -> {r.returncode}"
    return t


def service():
    """(state, pid) or None"""
    t = cmd("sc.exe", "queryex", "Sokol", ok=False)
    m = re.search(r"STATE\s+: (\d)", t), re.search(r"PID\s+: (\d+)", t)
    return (int(m[0][1]), int(m[1][1])) if m[0] else None


class Installed(unittest.TestCase):
    """One long story, in the order of the names."""

    @classmethod
    def setUpClass(cls):
        if service() or os.path.exists(DATA):
            raise unittest.SkipTest("SOKOL is installed here")
        shutil.rmtree(TOP, ignore_errors=True)
        cls.exe = TOP + "\\prenos\\sokol.exe"
        os.makedirs(TOP + "\\prenos")
        shutil.copy(EXE, cls.exe)
        cls.d = TOP + "\\Naročila"
        for i in range(30):
            write(f"{cls.d}\\2026\\N26-000{i % 3} Stroj\\RISBE\\{i}.dwg")
        write(cls.d + "\\2026\\ponudba.pdf")
        # only administrators may read it, as a folder can be on a real server
        cmd("icacls", cls.d, "/inheritance:r", "/grant", "*S-1-5-32-544:(OI)(CI)F", "*S-1-5-18:(OI)(CI)F")
        cmd("net", "share", "Narocila=" + cls.d)
        cls.sova = Sova(KEY)

    @classmethod
    def tearDownClass(cls):
        cmd("sc.exe", "stop", "Sokol", ok=False)
        cmd("sc.exe", "delete", "Sokol", ok=False)
        cmd("net", "share", "Narocila", "/delete", "/y", ok=False)

    def setUp(self):
        faulthandler.dump_traceback_later(400, exit=True)     # a test that hangs has to say where

    def log(self):
        t = ""
        for n in os.listdir(DATA + "\\log"):
            with open(f"{DATA}\\log\\{n}", encoding="utf-8") as f:
                t += f.read()
        return t

    def test_01_not_an_administrator(self):
        out = TOP + "\\prenos\\out.txt"
        cmd("icacls", TOP + "\\prenos", "/grant", "*S-1-5-19:(OI)(CI)M")          # "local service": an account without an administrator's rights
        cmd("schtasks", "/create", "/f", "/tn", "Preizkus", "/sc", "once", "/st", "00:00", "/ru", "NT AUTHORITY\\LOCAL SERVICE", "/tr", f'cmd /c ""{self.exe}" setup > "{out}""')
        try:
            cmd("schtasks", "/run", "/tn", "Preizkus")
            until(lambda: "Zaženi kot skrbnik" in pathlib.Path(out).read_text("utf-8"), 30, "the message")
            self.assertIsNone(service())
        finally:
            cmd("schtasks", "/delete", "/f", "/tn", "Preizkus")

    def test_01b_downloaded_file(self):
        """A file with the mark that browsers give to downloads, started from PowerShell; then the way the guide describes."""
        with open(self.exe + ":Zone.Identifier", "w") as f:
            f.write("[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://github.com/\r\n")
        c = ["powershell", "-NoProfile", "-Command", f"[Console]::OutputEncoding = [Text.Encoding]::UTF8; & '{self.exe}' check '{self.d}'"]
        t = cmd(*c)
        print("    | " + t.strip().replace("\r", "").replace("\n", "\n    | "))
        self.assertIn("datotek: 31, od tega risb: 30,", t)
        self.assertIn("Nič ni bilo poslano", t)
        t = cmd(*c[:-1], c[-1].replace(self.d, self.d + "\\2026\\N26-0001 Stroj\\"))      # a space in the name and a backslash at the end, as the Tab key writes it
        self.assertIn("datotek: 10,", t)
        cmd("powershell", "-NoProfile", "-Command", f"Unblock-File '{self.exe}'")
        self.assertFalse(os.path.exists(self.exe + ":Zone.Identifier"))
        self.assertIsNone(service())

    def test_02_setup_in_a_real_console(self):
        """Typed as a person types it. SOVA is there; the service may not read the folder, so the setup offers the right."""
        s = Screen(f'"{self.exe}" setup')
        s.wait("Vklopim iskanje?")
        s.type("mogoče")
        s.wait("Vpiši d ali n")
        s.wait("Vklopim iskanje?")
        s.type("")
        s.wait("[8098]")
        # somebody starts it once more in another window
        r = subprocess.run([self.exe, "setup"], stdin=subprocess.DEVNULL, capture_output=True, timeout=60)
        self.assertEqual(r.returncode, 1)
        self.assertIn("že teče v drugem oknu", r.stdout.decode("utf-8"))
        s.type("80")
        s.wait("od 1024 do 65535")
        s.wait("[8098]")
        s.type("")
        s.wait("Naslov SOVE")
        s.type("192.168.1.10")
        s.wait("mora biti takšen")
        s.wait("Naslov SOVE")
        s.type(self.sova.url)
        s.wait("ni šifrirana")
        s.wait("se ne vidi)")
        s.type("geslo")
        s.wait("se začne s")
        s.wait("se ne vidi)")
        s.type(KEY)
        s.wait("vneseno, znakov: " + str(len(KEY)))
        s.wait("Mapa:")
        for typed, answer in (("", "vsaj eno mapo"), (self.d + "\\2026\\ponudba.pdf", "je datoteka"), ("\\\\streznik\\Narocila", "omrežna pot")):
            s.type(typed)
            s.wait(answer)
            s.wait("Mapa:")
        s.type(TOP + "\\Naročilo")                     # a mistake
        s.wait("Preveri črkovanje")
        s.wait("Mapa:")
        s.type(self.d)
        s.wait("[narocila]")
        s.type("")
        s.wait("na drugih računalnikih [\\\\" + os.environ["COMPUTERNAME"] + "\\Narocila]")
        s.type("")
        s.wait("(Enter = ne)")
        s.type("")
        s.wait("[RISBE]")
        s.type("")
        s.wait("[02:00]")
        s.type("")
        s.wait("sprejme ključ")
        s.wait("Ga izvedem?")
        s.type("d")
        s.wait("zdaj v redu")
        s.wait("Nameščeno")
        self.assertEqual(s.end(), 0)
        print("    | " + re.sub(r"\x1b\[[0-9;?]*[A-Za-z]|\x1b\][^\x07]*\x07", "", s.text).replace("\r", "").replace("\n", "\n    | "))
        self.assertNotIn(KEY, s.text)
        self.assertNotIn(KEY[5:12], s.text)
        self.assertNotIn("processed", s.text)            # what icacls says in the language of Windows
        same(self.sova, self.d, 10)
        self.assertEqual(len(self.sova.files("narocila")), 30)

    def test_03_how_it_is_installed(self):
        c = cmd("sc.exe", "qc", "Sokol")
        self.assertRegex(c, r"START_TYPE\s+: 2\s+AUTO_START\s*\n")
        self.assertRegex(c, r"SERVICE_START_NAME\s*: NT SERVICE\\Sokol")
        self.assertIn(f'"{INSTALLED}" service', c)
        f = cmd("sc.exe", "qfailure", "Sokol")
        self.assertEqual(len(re.findall(r"RESTART -- Delay = 60000", f)), 3, f)
        self.assertRegex(cmd("sc.exe", "qfailureflag", "Sokol"), r"FAILURE_ACTIONS_ON_NONCRASH_FAILURES:\s+TRUE")
        p = cmd("powershell", "-NoProfile", "-Command", "(Get-CimInstance Win32_Process -Filter 'ProcessId=%d' | Invoke-CimMethod -MethodName GetOwner).User" % service()[1])
        self.assertEqual(p.strip(), "Sokol")
        # who may read the settings
        a = cmd("powershell", "-NoProfile", "-Command", f"(Get-Acl '{DATA}\\settings.json').Access | % {{ $_.IdentityReference.Value + '=' + $_.FileSystemRights }}")
        l = sorted(x.strip() for x in a.splitlines() if x.strip())
        self.assertEqual(len(l), 3, l)
        self.assertTrue(any(x.startswith("NT SERVICE\\Sokol=ReadAndExecute") for x in l), l)
        self.assertEqual(sorted(x.split("=")[0] for x in l), ["BUILTIN\\Administrators", "NT AUTHORITY\\SYSTEM", "NT SERVICE\\Sokol"])
        # the right on the drawings: only names of folders and files, nothing on the files themselves
        self.assertRegex(cmd("icacls", self.d), r"NT SERVICE\\Sokol:\(CI\)\(RX\)")
        self.assertNotIn("Sokol", cmd("icacls", self.d + "\\2026\\ponudba.pdf"))
        with open(DATA + "\\settings.json", encoding="utf-8") as x:
            t = x.read()
        self.assertNotIn(KEY, t)
        self.assertNotIn(KEY, self.log())
        # the only open port is the one for the search, and Windows itself holds it
        self.assertNotRegex(cmd("netstat", "-ano"), r"LISTENING\s+%d\s" % service()[1])
        self.assertRegex(cmd("netstat", "-ano"), r"TCP\s+0\.0\.0\.0:8098\s.*LISTENING\s+4\s")
        self.assertIn("NT SERVICE\\Sokol", cmd("netsh", "http", "show", "urlacl", "url=http://+:8098/"))
        f = cmd("powershell", "-NoProfile", "-Command", "$r = Get-NetFirewallRule -DisplayName SOKOL; $r.Direction; $r.Action; ($r | Get-NetFirewallPortFilter).LocalPort; ($r | Get-NetFirewallAddressFilter).RemoteAddress")
        self.assertEqual(f.split()[:3], ["Inbound", "Allow", "8098"])
        self.assertEqual(len(f.split()), 7, f)
        self.assertNotIn("Any", f)
        self.assertNotRegex(cmd("netstat", "-ano", "-p", "UDP"), r"\*:\*\s+%d\s" % service()[1])

    def test_04_changes_arrive(self):
        write(self.d + "\\2026\\N26-0001 Stroj\\RISBE\\nova.pdf", "123")
        until(lambda: "2026/N26-0001 Stroj/RISBE/nova.pdf" in self.sova.files("narocila"), 5)
        os.rename(self.d + "\\2026\\N26-0001 Stroj", self.d + "\\2026\\N26-0001 Peč")
        until(lambda: self.sova.files("narocila") == expected(self.d), 5)

    def test_04b_search(self):
        code, a = ask(8098, "/api/search", {"q": "n26-0001 pec nova"})
        self.assertEqual((code, a["found"], a["items"][0]["p"]), (200, 1, "2026/N26-0001 Peč/RISBE/nova.pdf"))
        self.assertEqual(a["folders"][0]["share"], "\\\\" + os.environ["COMPUTERNAME"] + "\\Narocila")
        self.assertEqual(ask(8098, "/api/search", {"q": "ponudba"})[1]["found"], 1)       # the search knows it, SOVA does not
        self.assertNotIn("2026/ponudba.pdf", self.sova.files("narocila"))

    def test_05_status(self):
        time.sleep(2.5)
        t = sokol(self.exe, "status")
        for x in ("teče od", self.d, "kratko ime: narocila", "32", "31", "ni je bilo", "Iskanje dela. Naslov za okno SOKOL: " + os.environ["COMPUTERNAME"]):
            self.assertIn(x, t)

    def test_06_killed_and_running_again(self):
        old = service()[1]
        for i in range(2):                               # also the second time
            cmd("taskkill", "/F", "/PID", str(service()[1]))
            t = until(lambda: service()[0] == 4 and service()[1] not in (0, old), 100, "running again", 0.5)
            print(f"    running again after {t:.0f} s")
            old = service()[1]
            write(self.d + f"\\2026\\po napaki {i}.dwg")
            same(self.sova, self.d, 20)

    def test_07_stops_quickly(self):
        self.sova.trouble = lambda m: ("slow", 25)      # in the middle of a request
        write(self.d + "\\2026\\pocasi.dwg")
        time.sleep(5)
        t = time.time()
        cmd("net", "stop", "Sokol")
        self.assertLess(time.time() - t, 10)
        self.assertEqual(service()[0], 1)
        self.sova.trouble = None
        time.sleep(65)
        self.assertEqual(service()[0], 1, "an ordinary stop is not a failure")
        self.assertIn("NE TEČE", sokol(self.exe, "status", code=1))

    def test_08_starts_without_sova_and_folder(self):
        self.sova.off()
        os.rename(self.d, TOP + "\\stran")
        write(TOP + "\\stran\\2026\\medtem.dwg")
        cmd("net", "start", "Sokol")
        time.sleep(15)
        self.assertEqual(service()[0], 4)
        t = sokol(self.exe, "status", code=1)
        self.assertIn(f"Mape {self.d} ni.", t)
        os.rename(TOP + "\\stran", self.d)
        until(lambda: "SOVA ne odgovarja na " + self.sova.url in sokol(self.exe, "status", code=None), 60, "status", 5)
        self.sova.on()
        same(self.sova, self.d, 60)
        until(lambda: subprocess.run([self.exe, "status"], capture_output=True).returncode == 0, 10, "all right again", 1)
        self.assertIn("rešeno", sokol(self.exe, "status"))

    def test_09_event_log(self):
        t = cmd("powershell", "-NoProfile", "-Command", "[Console]::OutputEncoding = [Text.Encoding]::UTF8; Get-WinEvent -FilterHashtable @{LogName='Application'; ProviderName='Sokol'} | % Message")
        for x in ("teče.", "se je ustavil", "ne odgovarja"):
            self.assertIn(x, t)
        self.assertNotIn("cannot be found", t)

    def test_10_update(self):
        """A newer file: here the same one with something added at the end."""
        new = TOP + "\\prenos\\nova.exe"
        shutil.copy(self.exe, new)
        with open(new, "ab") as f:
            f.write(b"newer")
        os.chmod(new, 0o444)                             # read-only, as after copying from a CD: the updates and the uninstall after this must not mind
        with open(DATA + "\\settings.json", encoding="utf-8") as f:
            before = json.load(f)
        old = service()[1]
        t = sokol(new, "setup", lines=[""] * 9)          # Enter keeps everything
        self.assertIn("Ustavljam storitev", t)
        self.assertIn("Nameščeno", t)
        self.assertEqual(*(hashlib.sha256(pathlib.Path(x).read_bytes()).hexdigest() for x in (new, INSTALLED)))
        self.assertFalse(os.path.exists(INSTALLED + ".new"))
        with open(DATA + "\\settings.json", encoding="utf-8") as f:
            after = json.load(f)
        self.assertNotEqual(before.pop("key"), "")
        after.pop("key")
        self.assertEqual(before, after)
        self.assertNotEqual(service()[1], old)
        write(self.d + "\\po posodobitvi.dwg")
        same(self.sova, self.d, 10)

    def test_11_second_folder_through_a_group(self):
        """A local group may already read the folder: the service is only added to it. Run from the installed copy."""
        e = TOP + "\\Arhiv"
        write(e + "\\stara.dwg")
        cmd("net", "localgroup", "Risbe branje", "/add")
        cmd("icacls", e, "/inheritance:r", "/grant", "*S-1-5-32-544:(OI)(CI)F", "*S-1-5-18:(OI)(CI)F", "Risbe branje:(OI)(CI)RX")
        t = sokol(INSTALLED, "setup", lines=["", "", "", "", "", "", e, "arhiv-star", "N:\\", "", "", "", "d"])
        self.assertIn("Skupina »Risbe branje«", t)
        until(lambda: self.sova.files("arhiv-star") == expected(e), 20)
        same(self.sova, self.d, 10)
        self.assertIn("Sokol", cmd("net", "localgroup", "Risbe branje"))
        self.assertNotIn("Sokol", cmd("icacls", e))

    def test_12_a_folder_is_taken_off(self):
        t = sokol(self.exe, "setup", lines=["", "", "", "", "-", "", "", "", "", ""])
        self.assertIn("Jemljem nazaj pravico", t)
        self.assertNotIn("Sokol", cmd("icacls", self.d))
        until(lambda: len(json.loads(pathlib.Path(DATA + "\\log\\status.json").read_text("utf-8"))["folders"]) == 1, 10)

    def test_13_uninstall_leaves_nothing(self):
        """From the installed copy, which cannot delete itself."""
        before = expected(self.d), expected(TOP + "\\Arhiv")
        t = sokol(INSTALLED, "uninstall", lines=["d", "d"])
        self.assertIn("SOKOL je odstranjen", t)
        self.nothing_left()
        self.assertNotIn("Sokol", cmd("net", "localgroup", "Risbe branje"))
        cmd("net", "localgroup", "Risbe branje", "/delete")
        self.assertEqual(before, (expected(self.d), expected(TOP + "\\Arhiv")))
        left = [n for n in os.listdir("C:\\Windows\\Temp") if n.startswith("sokol-")]
        self.assertEqual(len(left), 1)
        k = cmd("reg", "query", "HKLM\\SYSTEM\\CurrentControlSet\\Control\\Session Manager", "/v", "PendingFileRenameOperations")
        self.assertIn(left[0], k, "Windows does not know that it has to delete it")

    def nothing_left(self):
        self.assertIsNone(service())
        self.assertFalse(os.path.exists(PROGRAM))
        self.assertFalse(os.path.exists(DATA))
        self.assertNotIn("Sokol", cmd("reg", "query", "HKLM\\SYSTEM\\CurrentControlSet\\Services\\EventLog\\Application"))
        self.assertNotIn(":8098", cmd("netsh", "http", "show", "urlacl"))
        self.assertNotIn("SOKOL", cmd("netsh", "advfirewall", "firewall", "show", "rule", "name=all"))
        for x in (self.d, TOP + "\\Arhiv"):
            self.assertNotRegex(cmd("icacls", x), "Sokol|" + SID)

    def test_14_without_sova_and_keeping_the_settings(self):
        """SOVA has no part for SOKOL yet: the setup can be finished all the same. Uninstall from the downloaded file."""
        self.sova.off()
        first = ["", "", self.sova.url, KEY, self.d, "", "", "", "", ""]
        t = sokol(self.exe, "setup", lines=first + ["n"], code=1)
        self.assertIn("Nič ni bilo spremenjeno", t)
        self.assertIsNone(service())
        t = sokol(self.exe, "setup", lines=first + ["d", "d"])
        self.assertIn("SOVA ne odgovarja", t)
        self.assertEqual(service()[0], 4)
        t = sokol(self.exe, "uninstall", lines=["d", "n"])
        self.assertIn("ostali", t)
        self.assertIsNone(service())
        self.assertFalse(os.path.exists(PROGRAM))
        self.assertTrue(os.path.exists(DATA + "\\settings.json"))
        self.assertNotRegex(cmd("icacls", self.d), "Sokol|" + SID)
        # and again, with the kept settings and Enter; one more question because of SOVA, one because of the right
        self.sova.on()
        self.sova.live.clear()
        sokol(self.exe, "setup", lines=[""] * 9 + ["d"])
        same(self.sova, self.d, 20)
        sokol(self.exe, "uninstall", lines=["d", "d"])
        self.nothing_left()


    def test_15_only_the_search(self):
        """Without SOVA at all, on another port; then the search is switched off and SOVA is on."""
        t = sokol(self.exe, "setup", lines=["", "8123", "", self.d, "", "", "", "d"])
        self.assertIn("Naslov za okno SOKOL: " + os.environ["COMPUTERNAME"] + ":8123", t)
        self.assertNotIn("stik s SOVO", t)
        until(lambda: ask(8123, "/api/search", {"q": "ponudba"})[1]["found"] == 1, 10)
        t = sokol(self.exe, "setup", lines=["n", self.sova.url, KEY, "", "", "", ""])
        self.assertIn("Iskanje je izklopljeno", t)
        same(self.sova, self.d, 20)
        self.assertNotIn(":8123", cmd("netsh", "http", "show", "urlacl"))
        self.assertRaises(OSError, ask, 8123, "/api/state", {})
        sokol(self.exe, "uninstall", lines=["d", "d"])
        self.nothing_left()


if __name__ == "__main__":
    unittest.main(verbosity=2)
