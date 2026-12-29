"""Tests 11, 12 and 13 of docs/PLAN.md on a real Windows: setup, the settings of the page, the service, updating, uninstall. Needs an administrator.

It installs and removes the service "Sokol", so it must never run on a server where SOKOL is really used."""
import faulthandler, hashlib, json, os, pathlib, re, shutil, socket, subprocess, sys, time, unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from helper import EXE, OPENER, Admin, ask, expected, remove, same, secure, until, write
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


def code_of(t):
    return re.search(r"Koda:\s+([A-Z2-9]{5}-[A-Z2-9]{5})\s", t)[1]


def typed(command, lines):
    """runs a command that the page shows, copied into PowerShell"""
    r = subprocess.run(["powershell", "-NoProfile", "-Command", "[Console]::OutputEncoding = [Text.Encoding]::UTF8; $OutputEncoding = [Text.UTF8Encoding]::new($false); $input | " + command + "; exit $LASTEXITCODE"], input="".join(x + "\n" for x in lines).encode(), capture_output=True, timeout=200, env=CLEAN)
    t = r.stdout.decode("utf-8", "replace") + r.stderr.decode("utf-8", "replace")
    print("    | " + t.strip().replace("\r", "").replace("\n", "\n    | "))
    assert r.returncode == 0, r.returncode
    return t


class Installed(unittest.TestCase):
    """One long story, in the order of the names."""
    page = Admin(8098)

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

    def test_02_setup_asks_nothing(self):
        t = sokol(self.exe, "setup")
        for x in ("Nameščeno", "Mapa še ni izbrana", f"http://{os.environ['COMPUTERNAME']}:8098/#nastavitve"):
            self.assertIn(x, t)
        self.assertEqual(self.page.raw("begin", code="AAAAA-AAAAA", password="skrivnost")[0], 422)
        self.page.begin(code_of(t).lower().replace("-", " "))
        self.assertEqual(Admin(8098).raw("begin", code=code_of(t), password="drugo geslo")[0], 422, "the code is good for one time")

    def test_02b_choosing(self):
        """The service may not read the folder: the page says which command to type."""
        begin = self.page("browse", path="")["items"]
        self.assertIn((self.d + "  (v skupni rabi: Narocila)", self.d), [(x["name"], x["path"]) for x in begin])
        self.assertIn("C:\\", [x["path"] for x in begin])
        self.assertIn("Naročila", [x["name"] for x in self.page("browse", path=TOP)["items"]])
        a = self.page("browse", path=self.d)
        self.assertEqual((a["denied"], a["items"], a["command"]), (True, [], f"& \"{INSTALLED}\" allow '{self.d}'"))
        for bad, why in ((TOP + "\\prenos\\sokol.exe", "je datoteka"), ("\\\\streznik\\Narocila", "omrežna pot"), (TOP + "\\Naročilo", "Preveri črkovanje"), ("Narocila", "celo pot"), ("Q:\\x", None)):
            code, a = self.page.raw("look", path=bad)
            self.assertEqual(code, 422, bad)
            self.assertIn(why or "", a["error"])
        for change, why in (({"url": "192.168.1.10"}, "mora biti takšen"), ({"url": self.sova.url, "key": "geslo"}, "se začne s"), ({"url": self.sova.url}, "ključ"), ({"night": "25:00"}, "takšna: 02:00"), ({"folders": [{"path": TOP}, {"path": TOP + "\\prenos"}]}, "prekriva")):
            code, a = self.page.raw("save", **{"url": "", "key": "", "night": "02:00", "inside": ["RISBE"], "folders": [], **change})
            self.assertEqual(code, 422, change)
            self.assertIn(why, a["error"])
        self.page("sova", url=self.sova.url, key=KEY)
        a = self.page.save([self.d], url=self.sova.url, key=KEY)
        self.assertNotIn(KEY, json.dumps(a))
        until(lambda: self.page("get")["status"]["folders"][0]["access"] == "denied", 10)
        time.sleep(2.5)                                  # the status is written every two seconds
        self.assertIn("NAPAKA", sokol(self.exe, "status", code=1))
        t = typed(self.page("get")["folders"][0]["command"], ["d"])
        self.assertIn("samo gledati imena", t)
        self.assertNotIn("processed", t)                 # what icacls says in the language of Windows
        same(self.sova, self.d, 70)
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
        # who may read what the setup decided, and what was chosen on the page
        for file, right in (("install.json", "ReadAndExecute"), ("nastavitve\\settings.json", "Modify")):
            a = cmd("powershell", "-NoProfile", "-Command", f"(Get-Acl '{DATA}\\{file}').Access | % {{ $_.IdentityReference.Value + '=' + $_.FileSystemRights }}")
            l = sorted(x.strip() for x in a.splitlines() if x.strip())
            self.assertEqual(sorted(x.split("=")[0] for x in l), ["BUILTIN\\Administrators", "NT AUTHORITY\\SYSTEM", "NT SERVICE\\Sokol"])
            self.assertTrue(any(x.startswith("NT SERVICE\\Sokol=" + right) for x in l), l)
        # the right on the drawings: only names of folders and files, nothing on the files themselves
        self.assertRegex(cmd("icacls", self.d), r"NT SERVICE\\Sokol:\(CI\)\(RX\)")
        self.assertNotIn("Sokol", cmd("icacls", self.d + "\\2026\\ponudba.pdf"))
        with open(DATA + "\\nastavitve\\settings.json", encoding="utf-8") as x:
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
        for x in ("teče od", self.d, "kratko ime: narocila", "32", "31", "rešeno", f"Iskanje dela. Naslov: http://{os.environ['COMPUTERNAME']}:8098"):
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
        read = lambda: [pathlib.Path(DATA + "\\" + x).read_text("utf-8") for x in ("nastavitve\\settings.json", "install.json")]
        before, old = read(), service()[1]
        t = sokol(new, "setup")
        self.assertIn("Ustavljam storitev", t)
        self.assertIn("Posodobljeno. Nastavitve so ostale.", t)
        self.assertNotIn("Koda:", t)
        self.assertEqual(*(hashlib.sha256(pathlib.Path(x).read_bytes()).hexdigest() for x in (new, INSTALLED)))
        self.assertFalse(os.path.exists(INSTALLED + ".new"))
        self.assertEqual(read(), before)
        self.assertNotEqual(service()[1], old)
        self.page.enter()
        write(self.d + "\\po posodobitvi.dwg")
        same(self.sova, self.d, 10)

    def test_10b_stopped_while_it_starts(self):
        """Setup closed in the middle and started again at once finds a service that is just starting."""
        for i in range(8):
            cmd("net", "stop", "Sokol")
            cmd("sc.exe", "start", "Sokol")
            t = sokol(self.exe, "setup")
            self.assertIn("Posodobljeno", t)
        self.page.enter()
        same(self.sova, self.d, 20)

    def test_11_second_folder_through_a_group(self):
        """A local group may already read the folder: the service is only added to it."""
        e = TOP + "\\Arhiv"
        write(e + "\\stara.dwg")
        cmd("net", "localgroup", "Risbe branje", "/add")
        cmd("icacls", e, "/inheritance:r", "/grant", "*S-1-5-32-544:(OI)(CI)F", "*S-1-5-18:(OI)(CI)F", "Risbe branje:(OI)(CI)RX")
        self.page.save([self.d, {"path": e, "share": "N:\\", "name": "arhiv-star"}])
        t = sokol(INSTALLED, "allow", e, lines=[""])
        self.assertIn("Skupina »Risbe branje«", t)
        self.assertIn("prijavi znova", t)
        until(lambda: self.sova.files("arhiv-star") == expected(e), 20)
        same(self.sova, self.d, 10)
        self.assertIn("Sokol", cmd("net", "localgroup", "Risbe branje"))
        self.assertNotIn("Sokol", cmd("icacls", e))
        self.page.enter()

    def test_12_a_folder_is_taken_off(self):
        """On the page; the next setup takes the right back."""
        self.page.save([TOP + "\\Arhiv"])
        t = sokol(self.exe, "setup")
        self.assertIn("Jemljem nazaj pravico", t)
        self.assertNotIn("Sokol", cmd("icacls", self.d))
        self.assertEqual([x["name"] for x in self.page.enter()("get")["folders"]], ["arhiv-star"])

    def test_12b_forgotten_password(self):
        t = sokol(INSTALLED, "password")
        old = Admin(8098).enter()                        # still good until the code is used
        new = Admin(8098).begin(code_of(t), "novo geslo")
        self.assertEqual(old.raw("get")[0], 401)
        self.assertEqual(len(new("get")["folders"]), 1)

    def test_12c_from_the_version_before(self):
        """0.3.0 had one file, written by the setup, and asked for everything there. Folders, SOVA, the key, the port and the rights stay."""
        cmd("net", "stop", "Sokol")
        own, i = (json.loads(pathlib.Path(DATA + "\\" + x).read_text("utf-8")) for x in ("nastavitve\\settings.json", "install.json"))
        shutil.rmtree(DATA + "\\nastavitve")
        os.remove(DATA + "\\install.json")
        with open(DATA + "\\settings.json", "w", encoding="utf-8") as f:
            json.dump({k: own[k] for k in ("url", "key", "folders", "inside", "night")} | {"port": 8098, "grants": i["grants"]}, f)
        self.sova.live.clear()
        t = sokol(self.exe, "setup")
        self.assertIn("Posodobljeno", t)
        until(lambda: self.sova.files("arhiv-star") == expected(TOP + "\\Arhiv"), 20)
        self.assertFalse(os.path.exists(DATA + "\\settings.json"), "the old file with the key is still there")
        self.assertEqual(json.loads(pathlib.Path(DATA + "\\install.json").read_text())["grants"], i["grants"])
        self.page.begin(code_of(t))
        self.assertEqual([x["name"] for x in self.page("get")["folders"]], ["arhiv-star"])

    def test_12d_https(self):
        """A certificate from this server's own authority, held by Windows; plain http stays; an update keeps it."""
        name = os.environ["COMPUTERNAME"].lower()
        self.page.enter()
        self.assertEqual(self.page("get")["https"], "")
        t = typed(self.page("get")["httpsCommand"], [])
        self.assertIn(f"https://{name}:8446", t)
        names = re.findall(r"  (https://\S+:8446)", t)
        self.assertEqual(len(names), 2, "the name and the number")
        with OPENER.open(f"http://{name}:8098/ca.crt", timeout=10) as r:
            ca = r.read().decode()
        self.assertIn("BEGIN CERTIFICATE", ca)
        self.assertNotIn("PRIVATE", ca)
        for x in names:
            self.assertIn("SOKOL", secure(x + "/", ca)[1])
            self.assertEqual(secure(x + "/api/state", ca, {}, {"Origin": x})[0], 200)
            self.assertEqual(secure(x + "/api/state", ca, {}, {"Origin": x.replace("https", "http")})[0], 403)
        # and as a program of Windows sees it, which trusts the authority through the store
        self.assertIn("200", cmd("powershell", "-NoProfile", "-Command", f"(Invoke-WebRequest -UseBasicParsing {names[0]}/).StatusCode"))
        self.page.enter()
        self.assertEqual(self.page("get")["https"], names[1])
        self.assertIn("Varna povezava: https://", sokol(INSTALLED, "status"))
        f = cmd("powershell", "-NoProfile", "-Command", "(Get-NetFirewallRule -DisplayName SOKOL | Get-NetFirewallPortFilter).LocalPort")
        self.assertEqual(f.split(), ["8098", "8446"])
        sokol(self.exe, "setup")
        sokol(INSTALLED, "https")                        # once more: another certificate, the same authority
        self.assertEqual(secure(names[1] + "/api/state", ca, {})[0], 200)
        sokol(INSTALLED, "https", "off")
        self.assertRaises(OSError, secure, names[1] + "/", ca)
        self.assertEqual(ask(8098, "/api/state", {})[0], 200)
        self.no_certificates()
        sokol(INSTALLED, "https")                        # the uninstall takes it away too

    def no_certificates(self):
        self.assertNotIn("8446", cmd("netsh", "http", "show", "sslcert"))
        self.assertEqual(cmd("powershell", "-NoProfile", "-Command", "(Get-ChildItem Cert:\\LocalMachine\\My, Cert:\\LocalMachine\\Root | Where-Object { $_.Subject -like '*SOKOL*' -or $_.Issuer -like '*SOKOL*' }).Count").strip(), "0")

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
        self.no_certificates()
        self.assertFalse(os.path.exists(PROGRAM))
        self.assertFalse(os.path.exists(DATA))
        self.assertNotIn("Sokol", cmd("reg", "query", "HKLM\\SYSTEM\\CurrentControlSet\\Services\\EventLog\\Application"))
        self.assertNotIn(":8098", cmd("netsh", "http", "show", "urlacl"))
        self.assertNotIn("SOKOL", cmd("netsh", "advfirewall", "firewall", "show", "rule", "name=all"))
        for x in (self.d, TOP + "\\Arhiv"):
            self.assertNotRegex(cmd("icacls", x), "Sokol|" + SID)

    def test_14_keeping_the_settings(self):
        """Another port because the usual one is taken; uninstall from the downloaded file keeps the settings and the password, and the next setup shows no code."""
        other = socket.socket()
        other.bind(("0.0.0.0", 8098))
        other.listen()
        t = sokol(self.exe, "setup")
        self.assertIn(":8198/#nastavitve", t)
        page = Admin(8198).begin(code_of(t))
        typed(page("browse", path=self.d)["command"], ["d"])
        page.save([self.d])
        until(lambda: ask(8198, "/api/search", {"q": "ponudba"})[1]["found"] == 1, 10)
        self.assertIn("že uporablja drug program", sokol(self.exe, "setup", "8098", code=1))
        until(lambda: service()[0] == 4, 10, "the old one goes on")
        other.close()
        t = sokol(self.exe, "uninstall", lines=["d", "n"])
        self.assertIn("ostali", t)
        self.assertIsNone(service())
        self.assertFalse(os.path.exists(PROGRAM))
        self.assertTrue(os.path.exists(DATA + "\\nastavitve\\settings.json"))
        self.assertNotRegex(cmd("icacls", self.d), "Sokol|" + SID)
        t = sokol(self.exe, "setup", code=1)             # the right was taken back, and it says so
        self.assertNotIn("Koda:", t)
        typed(Admin(8198).enter()("get")["folders"][0]["command"], ["d"])
        until(lambda: ask(8198, "/api/search", {"q": "ponudba"})[1]["found"] == 1, 70)
        sokol(self.exe, "setup", "8123")
        self.assertNotIn(":8198/", cmd("netsh", "http", "show", "urlacl"))
        until(lambda: ask(8123, "/api/search", {"q": "ponudba"})[1]["found"] == 1, 10)
        sokol(self.exe, "uninstall", lines=["d", "d"])
        self.nothing_left()


if __name__ == "__main__":
    unittest.main(verbosity=2)
