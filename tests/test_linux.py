"""The server program on a real Linux with systemd: setup, the service, rights, the firewall, updating, uninstall. Needs root (sudo) and the program setfacl.

It installs and removes the service "sokol", so it must never run on a server where SOKOL is really used. Run: sudo SOKOL_EXE=... python3 tests/test_linux.py"""
import hashlib, json, os, pathlib, pty, pwd, re, select, shutil, signal, stat, subprocess, sys, time, unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from helper import EXE, Sokol, ask, expected, free_port, same, until, write
from sova import Sova

KEY = "sova_Zelo-Skrivno-9f3b1c7e"
TOP, HOME = "/srv/Preizkus risb", "/home/preizkus"
PROGRAM, DATA, LOGS, LINK, UNIT, LIMIT = "/opt/sokol", "/etc/sokol", "/var/log/sokol", "/usr/local/bin/sokol", "/etc/systemd/system/sokol.service", "/etc/sysctl.d/60-sokol.conf"
HOST = os.uname().nodename.split(".")[0].upper()


def cmd(*a, ok=True):
    r = subprocess.run(a, capture_output=True, stdin=subprocess.DEVNULL, timeout=120)
    t = r.stdout.decode("utf-8", "replace") + r.stderr.decode("utf-8", "replace")
    if ok and r.returncode:
        raise AssertionError(f"{a} -> {r.returncode}: {t}")
    return t


def show(t):
    print("    | " + t.strip().replace("\r", "").replace("\n", "\n    | "))


def sokol(exe, *a, lines=(), code=0):
    r = subprocess.run([exe, *a], input="".join(x + "\n" for x in lines).encode(), capture_output=True, timeout=400)
    t = r.stdout.decode("utf-8") + r.stderr.decode("utf-8")
    show(t)
    assert KEY not in t, "the key is on the screen"
    assert "Windows" not in t.replace("Če Windows strežnika", ""), "a word about Windows on Linux"
    assert code is None or r.returncode == code, f"{a} -> {r.returncode}"
    return t


def service():
    """(state, pid) or None"""
    if not os.path.exists(UNIT):
        return None
    v = dict(x.split("=", 1) for x in cmd("systemctl", "show", "sokol", "-p", "ActiveState", "-p", "MainPID").split())
    return v["ActiveState"], int(v["MainPID"])


def acl(path):
    return cmd("getfacl", "-pc", path)


class Terminal:
    """a real terminal for the setup: typed letters, hidden key"""

    def __init__(self, *command):
        self.text, self.seen = "", 0
        self.pid, self.fd = pty.fork()
        if not self.pid:
            os.execv(command[0], command)

    def read(self, seconds):
        if select.select([self.fd], [], [], seconds)[0]:
            try:
                self.text += os.read(self.fd, 65536).decode("utf-8", "replace")
                return True
            except OSError:
                pass
        return False

    def wait(self, words, seconds=60):
        end = time.time() + seconds
        while words not in self.text[self.seen:]:
            self.read(0.2)
            assert time.time() < end, f"»{words}« did not come. The last text: {self.text[-600:]}"
        self.seen = self.text.index(words, self.seen) + len(words)

    def type(self, s):
        time.sleep(0.1)
        os.write(self.fd, (s + "\r").encode())

    def end(self):
        while self.read(5):
            pass
        return os.waitstatus_to_exitcode(os.waitpid(self.pid, 0)[1])


class Installed(unittest.TestCase):
    """One long story, in the order of the names."""

    @classmethod
    def setUpClass(cls):
        if os.geteuid() or not os.path.exists("/run/systemd/system"):
            raise unittest.SkipTest("only as root on a Linux with systemd")
        if service() or os.path.exists(DATA):
            raise unittest.SkipTest("SOKOL is installed here")
        cls.exe = TOP + "/prenos/sokol"
        os.makedirs(TOP + "/prenos")
        shutil.copy(EXE, cls.exe)
        os.chmod(cls.exe, 0o755)
        # a folder in somebody's home, as at a first trial: nobody else may go through the home itself
        cmd("useradd", "-m", "-d", HOME, "preizkus")
        os.chmod(HOME, 0o750)
        cls.d = HOME + "/Naročila"
        for i in range(30):
            write(f"{cls.d}/2026/N26-000{i % 3} Stroj/RISBE/{i}.dwg")
        write(cls.d + "/2026/ponudba.pdf")
        write(cls.d + "/2026/N26-0001 Stroj/RISBE/0.bak")
        cmd("chown", "-R", "preizkus:preizkus", cls.d)
        cls.conf = None if os.path.exists("/etc/samba/smb.conf") else "/etc/samba/smb.conf"
        if cls.conf:
            write(cls.conf, f"[global]\n  workgroup = X\n[Narocila]\n  path = {cls.d}\n[drugo]\n  path = {HOME}\n[Skrito$]\n  path = {cls.d}\n")
        cls.watches = cmd("sysctl", "-n", "fs.inotify.max_user_watches").strip()
        cls.sova = Sova(KEY)

    @classmethod
    def tearDownClass(cls):
        cmd("ufw", "--force", "disable", ok=False)
        if service():
            subprocess.run([cls.exe, "uninstall"], input=b"d\nd\n")
        cmd("sysctl", "-w", "fs.inotify.max_user_watches=" + cls.watches)
        cmd("userdel", "-r", "preizkus", ok=False)
        cmd("groupdel", "risbe", ok=False)
        shutil.rmtree(TOP)
        if cls.conf:
            os.remove(cls.conf)

    def log(self):
        return "".join(p.read_text("utf-8") for p in pathlib.Path(LOGS).glob("*.log"))

    def test_01_without_rights(self):
        for c in ("setup", "status", "uninstall"):
            r = subprocess.run(["runuser", "-u", "nobody", "--", self.exe, c], capture_output=True)
            self.assertEqual(r.returncode, 1)
            self.assertIn("napiši sudo", r.stdout.decode())
        t = sokol(self.exe, "service", code=1)
        self.assertIn("uporablja samo systemd", t)
        t = sokol(self.exe, "check", self.d + "/")
        self.assertIn("datotek: 32, od tega risb: 30,", t)
        self.assertIn("Nič ni bilo poslano", t)
        self.assertIsNone(service())

    def test_01b_another_user_with_this_name(self):
        """The account of somebody else is never used and never deleted."""
        cmd("useradd", "-M", "-c", "Janez", "sokol")
        try:
            t = sokol(self.exe, "setup", lines=[""] * 9, code=1)
            self.assertIn("ki ni od te storitve", t)
            self.assertEqual(pwd.getpwnam("sokol").pw_gecos, "Janez")
            for p in (PROGRAM, DATA, UNIT, LINK):
                self.assertFalse(os.path.exists(p), p)
        finally:
            cmd("userdel", "sokol")

    def test_02_setup_in_a_real_terminal(self):
        """Typed as a person types it. SOVA is there; the service may not go through the home, so the setup offers exactly that."""
        cmd("sysctl", "-w", "fs.inotify.max_user_watches=8192")
        s = Terminal(self.exe, "setup")
        s.wait("Vklopim iskanje?")
        s.type("mogoče")
        s.wait("Vpiši d ali n")
        s.type("")
        s.wait("[8098]")
        r = subprocess.run([self.exe, "setup"], stdin=subprocess.DEVNULL, capture_output=True, timeout=60)
        self.assertEqual(r.returncode, 1)
        self.assertIn("že teče v drugem oknu", r.stdout.decode("utf-8"))
        s.type("")
        s.wait("Naslov SOVE")
        s.type(self.sova.url)
        s.wait("se ne vidi)")
        s.type(KEY)
        s.wait("vneseno, znakov: " + str(len(KEY)))
        s.wait("/srv/Narocila")
        s.wait("Mapa:")
        for typed, answer in (("", "vsaj eno mapo"), (self.d + "/2026/ponudba.pdf", "je datoteka"), ("\\\\streznik\\Narocila", "omrežna pot"), ("Narocila", "Začne se s poševnico"), ("D:\\Narocila", "Začne se s poševnico"),
                              ("/", "pripada sistemu"), ("/proc/1", "pripada sistemu"), ("/tmp", "pripada sistemu"), (HOME + "/naročila", "velike in male črke")):
            s.type(typed)
            s.wait(answer)
            s.wait("Mapa:")
        s.type(self.d + "/")
        s.wait("[narocila]")
        s.type("")
        if self.conf:
            s.wait(f"na drugih računalnikih [\\\\{HOST}\\Narocila]")
            s.type("")
        else:
            s.wait("na drugih računalnikih")
            s.type(f"\\\\{HOST}\\Narocila")
        s.wait("(Enter = ne)")
        s.type("")
        s.wait("[RISBE]")
        s.type("")
        s.wait("[02:00]")
        s.type("")
        s.wait("sprejme ključ")
        s.wait("Dvigujem mejo")
        s.wait("samo pot skozi mapo " + HOME)
        s.wait(f"setfacl -m u:sokol:--x {HOME}")
        s.wait("Ga izvedem?")
        s.type("d")
        s.wait("zdaj v redu")
        s.wait("Nameščeno")
        self.assertEqual(s.end(), 0)
        show(re.sub(r"\x1b\[[0-9;?]*[A-Za-z]", "", s.text))
        self.assertNotIn(KEY, s.text)
        self.assertNotIn("Windows", s.text.replace("Če Windows strežnika", ""))
        same(self.sova, self.d, 10)
        self.assertEqual(len(self.sova.files("narocila")), 30)

    def test_03_how_it_is_installed(self):
        self.assertEqual(cmd("systemctl", "is-enabled", "sokol").strip(), "enabled")
        pid = service()[1]
        st = pathlib.Path(f"/proc/{pid}/status").read_text()
        uid = pwd.getpwnam("sokol")
        self.assertEqual(re.search(r"Uid:\s+(\d+)", st)[1], str(uid.pw_uid))
        self.assertLess(uid.pw_uid, 1000)
        self.assertEqual(uid.pw_shell, "/usr/sbin/nologin")
        for x in ("CapEff", "CapPrm", "CapBnd", "CapAmb"):
            self.assertEqual(int(re.search(x + r":\s+(\w+)", st)[1], 16), 0, x)
        self.assertEqual(re.search(r"NoNewPrivs:\s+(\d)", st)[1], "1")
        # who may read the settings, where the key is
        self.assertEqual((stat.S_IMODE(os.stat(DATA).st_mode), os.stat(DATA).st_uid, os.stat(DATA).st_gid), (0o750, 0, uid.pw_gid))
        r = subprocess.run(["runuser", "-u", "nobody", "--", "cat", DATA + "/settings.json"], capture_output=True)
        self.assertNotEqual(r.returncode, 0)
        r = subprocess.run(["runuser", "-u", "sokol", "--", "touch", DATA + "/x"], capture_output=True)
        self.assertNotEqual(r.returncode, 0, "the service can write its settings")
        st = os.stat(DATA + "/settings.json")
        self.assertEqual((stat.S_IMODE(st.st_mode), st.st_uid, st.st_gid), (0o640, 0, uid.pw_gid))
        self.assertNotIn(KEY, self.log())
        self.assertNotIn(KEY, cmd("journalctl", "-u", "sokol", "--no-pager"))
        # only the way through the home, not what is in it, and nothing on the folder with the files
        self.assertIn("user:sokol:--x", acl(HOME))
        self.assertNotEqual(subprocess.run(["runuser", "-u", "sokol", "--", "ls", HOME], capture_output=True).returncode, 0)
        self.assertNotIn("sokol", acl(self.d))
        self.assertEqual((os.stat(PROGRAM + "/sokol").st_uid, stat.S_IMODE(os.stat(PROGRAM + "/sokol").st_mode), os.readlink(LINK)), (0, 0o755, PROGRAM + "/sokol"))
        # the only open port is the one for the search
        ports = [l for l in cmd("ss", "-Hltnup").splitlines() if f"pid={pid}," in l]
        self.assertEqual(len(ports), 1, ports)
        self.assertIn(":8098", ports[0])
        self.assertGreaterEqual(int(cmd("sysctl", "-n", "fs.inotify.max_user_watches")), 524288)

    def test_04_changes_arrive(self):
        write(self.d + "/2026/N26-0001 Stroj/RISBE/nova.pdf", "123")
        until(lambda: "2026/N26-0001 Stroj/RISBE/nova.pdf" in self.sova.files("narocila"), 5)
        os.rename(self.d + "/2026/N26-0001 Stroj", self.d + "/2026/N26-0001 Peč")
        until(lambda: self.sova.files("narocila") == expected(self.d), 5)
        os.makedirs(self.d + "/2026/N26-0009 Nov/RISBE/globoko")
        write(self.d + "/2026/N26-0009 Nov/RISBE/globoko/a.dwg")
        until(lambda: self.sova.files("narocila") == expected(self.d), 5)
        write(self.d + "/2026/N26-0009 Nov/RISBE/globoko/b.dwg")        # in a folder that was not there at the start
        until(lambda: self.sova.files("narocila") == expected(self.d), 5)
        shutil.rmtree(self.d + "/2026/N26-0009 Nov")
        until(lambda: self.sova.files("narocila") == expected(self.d), 8)

    def test_04b_search(self):
        code, a = ask(8098, "/api/search", {"q": "n26-0001 pec nova"})
        self.assertEqual((code, a["found"], a["items"][0]["p"]), (200, 1, "2026/N26-0001 Peč/RISBE/nova.pdf"))
        self.assertEqual(a["folders"][0]["share"], f"\\\\{HOST}\\Narocila")
        self.assertEqual(ask(8098, "/api/search", {"q": "ponudba"})[1]["found"], 1)
        a = ask(8098, "/api/search", {"q": "n26-0001 0.bak", "hide": ["bak"]})[1]
        self.assertEqual((a["found"], a["hidden"]), (0, 1))

    def test_04c_names_that_linux_allows(self):
        """Names that differ only in big letters are two files; a name that is not valid text is left out and harms nobody; links are not followed; a folder that may not be read is counted."""
        q = self.d + "/2026/posebno"
        for n in ("Nosilec.dwg", "nosilec.dwg", "a:b?.dwg"):
            write(f"{q}/{n}")
        with open(os.fsencode(q) + b"/Plo\xb9\xe8a.dwg", "w") as f:
            f.write("x")
        os.symlink("/etc", q + "/povezava")
        os.makedirs(q + "/zaprto")
        write(q + "/zaprto/skrito.dwg")
        os.chmod(q + "/zaprto", 0o700)
        got = lambda: sorted(x.split("/")[-1] for x in self.sova.files("narocila") if "/posebno/" in x)
        until(lambda: got() == ["Nosilec.dwg", "a:b?.dwg", "nosilec.dwg"], 10, "the right names")
        time.sleep(3)
        self.assertEqual(got(), ["Nosilec.dwg", "a:b?.dwg", "nosilec.dwg"])
        self.assertIn("map brez pravice branja:  1", sokol(self.exe, "status"))
        cmd("systemctl", "restart", "sokol")                             # watching must begin although one folder is closed
        time.sleep(3)
        write(q + "/po zagonu.dwg")
        until(lambda: "po zagonu.dwg" in got(), 8)
        shutil.rmtree(os.fsencode(q))
        same(self.sova, self.d, 10)

    def test_05_status(self):
        time.sleep(2.5)
        t = sokol(LINK, "status")
        for x in ("teče od", self.d, "kratko ime: narocila", "ni je bilo", "Iskanje dela. Naslov za okno SOKOL: "):
            self.assertIn(x, t)
        address = re.search(r"okno SOKOL: (\S+)", t)[1]
        self.assertIn(address, cmd("ip", "-4", "addr"))

    def test_05b_only_the_local_network(self):
        """Another computer (a network of its own inside this one): from a company address it gets an answer, from an address of the internet it does not."""
        cmd("ip", "netns", "add", "drug")
        self.addCleanup(cmd, "ip", "netns", "del", "drug", ok=False)
        cmd("ip", "link", "add", "sk0", "type", "veth", "peer", "name", "sk1", "netns", "drug")
        cmd("ip", "addr", "add", "192.0.2.1/32", "dev", "sk0")
        cmd("ip", "link", "set", "sk0", "up")
        inside = ("ip", "netns", "exec", "drug")
        cmd(*inside, "ip", "link", "set", "sk1", "up")
        for a in ("192.168.77.5", "203.0.113.5"):
            cmd(*inside, "ip", "addr", "add", a + "/32", "dev", "sk1")
            cmd("ip", "route", "add", a + "/32", "dev", "sk0", "src", "192.0.2.1")
        cmd(*inside, "ip", "route", "add", "192.0.2.1/32", "dev", "sk1")
        code = lambda a: cmd(*inside, "curl", "-s", "-m", "10", "--noproxy", "192.0.2.1", "--interface", a, "-o", "/dev/null", "-w", "%{http_code}", "-H", "Content-Type: application/json", "-d", "{}", "http://192.0.2.1:8098/api/state", ok=False)
        self.assertEqual((code("192.168.77.5"), code("203.0.113.5")), ("200", "403"))

    def test_06_killed_and_running_again(self):
        old = service()[1]
        for i in range(2):
            os.kill(service()[1], signal.SIGKILL)
            t = until(lambda: service()[0] == "active" and service()[1] not in (0, old), 40, "running again", 0.5)
            print(f"    running again after {t:.0f} s")
            old = service()[1]
            write(self.d + f"/2026/po napaki {i}.dwg")
            same(self.sova, self.d, 20)

    def test_07_stops_quickly(self):
        self.sova.trouble = lambda m: ("slow", 25)                        # in the middle of a request
        write(self.d + "/2026/pocasi.dwg")
        time.sleep(5)
        t = time.time()
        cmd("systemctl", "stop", "sokol")
        self.assertLess(time.time() - t, 10)
        self.sova.trouble = None
        time.sleep(15)
        self.assertEqual(service()[0], "inactive", "an ordinary stop is not a failure")
        self.assertIn("NE TEČE", sokol(self.exe, "status", code=1))

    def test_08_starts_without_sova_and_folder(self):
        self.sova.off()
        os.rename(self.d, HOME + "/stran")
        write(HOME + "/stran/2026/medtem.dwg")
        cmd("systemctl", "start", "sokol")
        time.sleep(12)
        self.assertEqual(service()[0], "active")
        self.assertIn(f"Mape {self.d} ni.", sokol(self.exe, "status", code=1))
        os.rename(HOME + "/stran", self.d)
        until(lambda: "SOVA ne odgovarja na " + self.sova.url in sokol(self.exe, "status", code=None), 60, "status", 5)
        self.sova.on()
        same(self.sova, self.d, 60)
        until(lambda: subprocess.run([self.exe, "status"], capture_output=True).returncode == 0, 10, "all right again", 1)

    def test_08b_a_disk_goes_away(self):
        """Another disk lies at the place of the folder, then it is gone again. Nothing counts as deleted."""
        before = dict(self.sova.files("narocila"))
        cmd("mount", "-t", "tmpfs", "nekaj", self.d)
        try:
            write(self.d + "/tuje.dwg")
            time.sleep(6)
            self.assertEqual(self.sova.files("narocila"), before)
        finally:
            cmd("umount", self.d)
        write(self.d + "/2026/po disku.dwg")
        same(self.sova, self.d, 60)

    def test_09_journal(self):
        t = cmd("journalctl", "-u", "sokol", "--no-pager")
        for x in ("teče.", "se je ustavil", "ne odgovarja"):
            self.assertIn(x, t)

    def test_10_update(self):
        new = TOP + "/prenos/nova"
        shutil.copy(self.exe, new)
        with open(new, "ab") as f:
            f.write(b"newer")
        with open(DATA + "/settings.json", encoding="utf-8") as f:
            before = f.read()
        old = service()[1]
        t = sokol(new, "setup", lines=[""] * 9)                          # Enter keeps everything
        self.assertIn("Ustavljam storitev", t)
        self.assertIn("Nameščeno", t)
        self.assertEqual(*(hashlib.sha256(pathlib.Path(x).read_bytes()).hexdigest() for x in (new, PROGRAM + "/sokol")))
        with open(DATA + "/settings.json", encoding="utf-8") as f:
            self.assertEqual(f.read(), before)
        self.assertNotEqual(service()[1], old)
        write(self.d + "/po posodobitvi.dwg")
        same(self.sova, self.d, 10)

    def test_11_second_folder_through_a_group(self):
        """A group may already read the folder: the service is only added to it. Run from the installed copy."""
        e = TOP + "/Arhiv"
        write(e + "/leto/stara.dwg")
        cmd("groupadd", "risbe")
        cmd("chown", "-R", "root:risbe", e)
        cmd("chmod", "-R", "u=rwX,g=rXs,o=", e)
        t = sokol(LINK, "setup", lines=["", "", "", "", "", "", e, "arhiv-star", "N:\\", "", "", "", "d"])
        self.assertIn("Skupina »risbe«", t)
        until(lambda: self.sova.files("arhiv-star") == expected(e), 20)
        same(self.sova, self.d, 10)
        self.assertIn("risbe", cmd("id", "-nG", "sokol"))
        self.assertNotIn("sokol", acl(e))

    def test_11b_a_closed_folder(self):
        """Nobody but root may read it: the right is given on the folder, and holds also for new folders in it."""
        e = TOP + "/Zaprto"
        write(e + "/a/risba.dwg")
        os.chmod(e, 0o700)
        os.chmod(e + "/a", 0o700)
        t = sokol(self.exe, "setup", lines=["", "", "", "", "", "", "", "", e, "zaprto", "", "", "", "", "d"])
        self.assertIn("gledati imena v tej mapi", t)
        until(lambda: self.sova.files("zaprto") == expected(e), 20)
        old = os.umask(0o077)
        write(e + "/nova/globlje/druga.dwg")
        os.umask(old)
        until(lambda: self.sova.files("zaprto") == expected(e), 10, "a new folder")

    def test_12_folders_are_taken_off(self):
        t = sokol(self.exe, "setup", lines=["", "", "", "", "-", "", "", "-", "", "", "", ""])
        self.assertIn("Jemljem nazaj pravico", t)
        self.assertNotIn("sokol", acl(HOME))
        for d, _, f in os.walk(TOP + "/Zaprto"):
            for x in [d] + [d + "/" + n for n in f]:
                self.assertNotIn("sokol", acl(x), x)
        until(lambda: len(json.loads(pathlib.Path(LOGS + "/status.json").read_text("utf-8"))["folders"]) == 1, 10)

    def test_13_uninstall_leaves_nothing(self):
        """From the installed copy."""
        before = expected(self.d), expected(TOP + "/Arhiv")
        t = sokol(LINK, "uninstall", lines=["d", "d"])
        self.assertIn("SOKOL je odstranjen", t)
        self.nothing_left()
        self.assertEqual(before, (expected(self.d), expected(TOP + "/Arhiv")))

    def nothing_left(self):
        self.assertIsNone(service())
        for p in (PROGRAM, DATA, LOGS, UNIT, LIMIT):
            self.assertFalse(os.path.exists(p), p)
        self.assertFalse(os.path.lexists(LINK))
        self.assertRaises(KeyError, pwd.getpwnam, "sokol")
        self.assertIn("could not be found", cmd("systemctl", "status", "sokol", ok=False))
        self.assertNotIn("SOKOL", cmd("ufw", "show", "added", ok=False))

    def test_14_keeping_the_settings(self):
        """Only the search, in a folder that everybody may read; uninstall keeps the settings, and the next setup needs only Enter."""
        e = TOP + "/Javno"
        write(e + "/x.dwg")
        t = sokol(self.exe, "setup", lines=["", "8123", "", e, "", "", ""])
        self.assertRegex(t, r"Naslov za okno SOKOL: \S+:8123")
        self.assertNotIn("Ga izvedem", t)
        until(lambda: ask(8123, "/api/search", {"q": "x"})[1]["found"] == 1, 10)
        self.assertIn("ostale v", sokol(self.exe, "uninstall", lines=["d", "n"]))
        self.assertRaises(KeyError, pwd.getpwnam, "sokol")
        self.assertRaises(OSError, ask, 8123, "/api/state", {})
        sokol(self.exe, "setup", lines=[""] * 7)
        until(lambda: ask(8123, "/api/search", {"q": "x"})[1]["found"] == 1, 10)
        self.assertEqual(os.stat(LOGS).st_uid, pwd.getpwnam("sokol").pw_uid)

    def test_15_firewall(self):
        """With ufw switched on, the rules let only the usual company addresses through, and they go away with SOKOL."""
        if not shutil.which("ufw"):
            self.skipTest("no ufw here")
        cmd("ufw", "allow", "22/tcp", "comment", "moje")
        cmd("ufw", "--force", "enable")
        t = sokol(self.exe, "setup", lines=["", "8098", "", "", "", "", ""])
        self.assertIn("požarni zid ufw", t)
        rules = [l for l in cmd("ufw", "status").splitlines() if "SOKOL" in l]
        self.assertEqual(len(rules), 3, rules)
        self.assertTrue(all("8098/tcp" in l for l in rules), rules)
        self.assertNotIn("Anywhere", "".join(rules))
        sokol(self.exe, "setup", lines=["", "8100", "", "", "", "", ""])
        rules = [l for l in cmd("ufw", "status").splitlines() if "SOKOL" in l]
        self.assertEqual((len(rules), all("8100/tcp" in l for l in rules)), (3, True), rules)
        sokol(self.exe, "uninstall", lines=["d", "d"])
        self.assertIn("moje", cmd("ufw", "status"))
        cmd("ufw", "--force", "disable")
        cmd("ufw", "delete", "allow", "22/tcp")
        self.nothing_left()


class TooManyFolders(unittest.TestCase):
    def test_linux_does_not_watch_them_all(self):
        """More folders than Linux wants to watch: the list is made all the same, somebody is told what to do, and changes come with the look every ten minutes (here every six seconds)."""
        if os.geteuid():
            self.skipTest("needs root")
        was = cmd("sysctl", "-n", "fs.inotify.max_user_watches").strip()
        self.addCleanup(cmd, "sysctl", "-w", "fs.inotify.max_user_watches=" + was)
        d = "/srv/preizkus-veliko/Narocila"
        self.addCleanup(shutil.rmtree, "/srv/preizkus-veliko")
        for i in range(300):
            write(f"{d}/{i}/a.dwg")
        used = 0                                                          # by other programs of root
        for p in pathlib.Path("/proc").glob("[0-9]*/fdinfo/*"):
            try:
                used += p.read_text().count("inotify wd") if os.stat(p.parent.parent).st_uid == 0 else 0
            except OSError:
                pass
        cmd("sysctl", "-w", f"fs.inotify.max_user_watches={used + 100}")
        port = free_port()
        s = Sokol(d, "", port=port, quick=100)
        self.addCleanup(s.stop)
        count = lambda: ask(port, "/api/search", {"q": "", "kind": "cad"})[1]["found"]

        def tried(n):
            try:
                return count() == n
            except OSError:
                return False
        until(lambda: tried(300), 20, "the whole list")
        until(lambda: "ne dovoli spremljati" in s.log(), 5)
        for i in (0, 150, 299):
            write(f"{d}/{i}/nova.dwg")
        until(lambda: tried(303), 20, "the changes")

    def test_too_many_changes_at_once(self):
        """Linux loses notices when too many come at once. The list must be right all the same, and go on."""
        if os.geteuid():
            self.skipTest("needs root")
        was = cmd("sysctl", "-n", "fs.inotify.max_queued_events").strip()
        self.addCleanup(cmd, "sysctl", "-w", "fs.inotify.max_queued_events=" + was)
        cmd("sysctl", "-w", "fs.inotify.max_queued_events=50")
        d = "/srv/preizkus-hitro/Narocila"
        self.addCleanup(shutil.rmtree, "/srv/preizkus-hitro")
        for i in range(20):
            write(f"{d}/{i}/a.dwg")
        port = free_port()
        s = Sokol(d, "", port=port)
        self.addCleanup(s.stop)

        def tried(n):
            try:
                return ask(port, "/api/search", {"q": "", "kind": "cad"})[1]["found"] == n
            except OSError:
                return False
        until(lambda: tried(20), 20, "the whole list")
        ready = [f"{d}/{i % 20}/n{i}.dwg" for i in range(20000)]
        for p in ready:
            os.close(os.open(p, os.O_CREAT | os.O_WRONLY))
        until(lambda: tried(20020), 60, "all of them")
        print("    " + ("notices were lost" if "preveč sprememb naenkrat" in s.log() else "no notice was lost, so this shows little"))
        write(f"{d}/3/zadnja.dwg")
        until(lambda: tried(20021), 10, "one more later")


if __name__ == "__main__":
    unittest.main(verbosity=2)
