"""The server program on a real Linux with systemd: setup, the settings of the page, the service, rights, the firewall, updating, uninstall. Needs root (sudo) and the program setfacl.

It installs and removes the service "sokol", so it must never run on a server where SOKOL is really used. Run: sudo SOKOL_EXE=... python3 tests/test_linux.py"""
import hashlib, json, os, pathlib, pwd, re, shutil, signal, socket, stat, subprocess, sys, time, unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from helper import EXE, OPENER, Admin, Sokol, ask, expected, free_port, same, secure, until, write
from sova import Sova

KEY = "sova_Zelo-Skrivno-9f3b1c7e"
TOP, HOME = "/srv/Preizkus risb", "/home/preizkus"
PROGRAM, DATA, LOGS, OWN, LINK, UNIT, LIMIT = "/opt/sokol", "/etc/sokol", "/var/log/sokol", "/var/lib/sokol", "/usr/local/bin/sokol", "/etc/systemd/system/sokol.service", "/etc/sysctl.d/60-sokol.conf"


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
    assert "Windows" not in t.replace("Na računalniku z Windows", ""), "a word about Windows on Linux"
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


def code_of(t):
    return re.search(r"Koda:\s+([A-Z2-9]{5}-[A-Z2-9]{5})\s", t)[1]


def address():
    return cmd("ip", "-4", "route", "get", "192.0.2.1", ok=False).split("src ")[1].split()[0]


def typed(command, lines):
    """runs a command that the page shows, as somebody who copies it into a terminal (we are root already)"""
    r = subprocess.run(["sh", "-c", command.replace("sudo ", "", 1)], input="".join(x + "\n" for x in lines).encode(), capture_output=True, timeout=120)
    t = r.stdout.decode() + r.stderr.decode()
    show(t)
    assert r.returncode == 0, r.returncode
    return t


class Installed(unittest.TestCase):
    """One long story, in the order of the names."""
    page = Admin(8098)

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
        for c in ("setup", "status", "uninstall", "allow", "https", "password"):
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
            t = sokol(self.exe, "setup", code=1)
            self.assertIn("ki ni od te storitve", t)
            self.assertEqual(pwd.getpwnam("sokol").pw_gecos, "Janez")
            for p in (PROGRAM, DATA, UNIT, LINK):
                self.assertFalse(os.path.exists(p), p)
        finally:
            cmd("userdel", "sokol")

    def test_02_setup_asks_nothing(self):
        cmd("sysctl", "-w", "fs.inotify.max_user_watches=8192")
        t = sokol(self.exe, "setup")
        for x in ("Dvigujem mejo", "Nameščeno", "Mapa še ni izbrana", f"http://{address()}:8098/#nastavitve"):
            self.assertIn(x, t)
        self.assertEqual(ask(8098, "/api/admin", {"do": "state"})[1], {"version": re.search(r"SOKOL ([\d.]+)", t)[1], "password": False, "in": False, "ready": False, "reset": "sudo sokol password"})
        self.assertEqual(self.page.raw("begin", code="AAAAA-AAAAA", password="skrivnost")[0], 422)
        self.page.begin(code_of(t).lower().replace("-", " "))
        self.assertEqual(Admin(8098).raw("begin", code=code_of(t), password="drugo geslo")[0], 422, "the code is good for one time")

    def test_02b_choosing(self):
        """The folder lies in a home that nobody else may see: the page says which command to type."""
        begin = self.page("browse", path="")["items"]
        self.assertIn("/", [x["path"] for x in begin])
        self.assertIn("preizkus", [x["name"] for x in self.page("browse", path="/home")["items"]])
        a = self.page("browse", path=HOME)
        self.assertEqual((a["denied"], a["items"], a["command"]), (True, [], f"sudo sokol allow '{HOME}'"))
        for bad, why in ((HOME + "/Naročila/2026/ponudba.pdf", None), ("\\\\streznik\\Narocila", "omrežna pot"), ("Narocila", "Začne se s poševnico"), ("D:\\Narocila", "Začne se s poševnico"), ("/", "pripada sistemu"), ("/proc/1", "pripada sistemu"), ("/tmp", "pripada sistemu"),
                         ("/srv/ni", "velike in male črke"), (TOP + "/prenos/sokol", "je datoteka")):
            code, a = self.page.raw("look", path=bad)
            if why:
                self.assertEqual(code, 422, bad)
                self.assertIn(why, a["error"])
        self.assertIn("se začne s", self.page.raw("save", url=self.sova.url, key="geslo", night="02:00", inside=[], folders=[])[1]["error"])
        self.assertEqual(self.page.raw("sova", url=self.sova.url, key=KEY + "x")[0], 422)
        self.page("sova", url=self.sova.url, key=KEY)
        a = self.page.save([self.d], url=self.sova.url, key=KEY)
        self.assertNotIn(KEY, json.dumps(a))
        until(lambda: self.page("get")["status"]["folders"][0]["access"] == "denied", 10)
        time.sleep(2.5)                                  # the status is written every two seconds
        self.assertIn("NAPAKA", sokol(self.exe, "status", code=1))
        c = self.page("get")["folders"][0]["command"]
        self.assertEqual(c, f"sudo sokol allow '{self.d}'")
        t = typed(c, ["d"])
        self.assertIn(f"samo pot skozi mapo {HOME}", t)
        self.assertIn(f"setfacl -m u:sokol:--x {HOME}", t)
        same(self.sova, self.d, 70)
        self.assertEqual(len(self.sova.files("narocila")), 30)
        self.assertEqual(self.page("get")["folders"][0]["name"], "narocila")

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
        self.assertEqual((stat.S_IMODE(os.stat(OWN).st_mode), os.stat(OWN).st_uid), (0o700, uid.pw_uid))
        self.assertEqual((stat.S_IMODE(os.stat(DATA).st_mode), os.stat(DATA).st_uid, os.stat(DATA).st_gid), (0o750, 0, uid.pw_gid))
        r = subprocess.run(["runuser", "-u", "nobody", "--", "cat", OWN + "/settings.json"], capture_output=True)
        self.assertNotEqual(r.returncode, 0)
        r = subprocess.run(["runuser", "-u", "sokol", "--", "touch", DATA + "/x"], capture_output=True)
        self.assertNotEqual(r.returncode, 0, "the service can write what the setup decided")
        st = os.stat(DATA + "/install.json")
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
        self.assertEqual(a["folders"][0]["share"], f"\\\\{address()}\\Narocila" if self.conf else a["folders"][0]["share"])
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
        for x in ("teče od", self.d, "kratko ime: narocila", "ni je bilo", f"Iskanje dela. Naslov: http://{address()}:8098"):
            self.assertIn(x, t)

    def another_computer(self, url):
        """a network of its own inside this one: the answers for a company address and for an address of the internet"""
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
        code = lambda a: cmd(*inside, "curl", "-sk", "-m", "10", "--noproxy", "192.0.2.1", "--interface", a, "-o", "/dev/null", "-w", "%{http_code}", "-H", "Content-Type: application/json", "-d", "{}", url + "/api/state", ok=False)
        return code("192.168.77.5"), code("203.0.113.5")

    def test_05b_only_the_local_network(self):
        self.assertEqual(self.another_computer("http://192.0.2.1:8098"), ("200", "403"))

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
        read = lambda: (pathlib.Path(OWN + "/settings.json").read_text("utf-8"), pathlib.Path(DATA + "/install.json").read_text("utf-8"))
        before, old = read(), service()[1]
        t = sokol(new, "setup")
        self.assertIn("Ustavljam storitev", t)
        self.assertIn("Posodobljeno. Nastavitve so ostale.", t)
        self.assertNotIn("Koda:", t)
        self.assertEqual(*(hashlib.sha256(pathlib.Path(x).read_bytes()).hexdigest() for x in (new, PROGRAM + "/sokol")))
        self.assertEqual(read(), before)
        self.assertNotEqual(service()[1], old)
        self.page.enter()
        write(self.d + "/po posodobitvi.dwg")
        same(self.sova, self.d, 10)

    def test_11_second_folder_through_a_group(self):
        """A group may already read the folder: the service is only added to it. With the installed copy."""
        e = TOP + "/Arhiv"
        write(e + "/leto/stara.dwg")
        cmd("groupadd", "risbe")
        cmd("chown", "-R", "root:risbe", e)
        cmd("chmod", "-R", "u=rwX,g=rXs,o=", e)
        self.page.save([self.d, {"path": e, "share": "N:\\", "name": "arhiv-star"}])
        same(self.sova, self.d, 15)                                      # the list was made anew
        t = typed(self.page("get")["folders"][1]["command"], ["n", "d"])
        self.assertIn("Skupina »risbe«", t)
        self.assertIn("prijavi znova", t)
        until(lambda: self.sova.files("arhiv-star") == expected(e), 20)
        same(self.sova, self.d, 10)
        self.assertIn("risbe", cmd("id", "-nG", "sokol"))
        self.assertNotIn("sokol", acl(e))
        self.page.enter()

    def test_11b_a_closed_folder(self):
        """Nobody but root may read it: the right is given on the folder, and holds also for new folders in it."""
        e = TOP + "/Zaprto"
        write(e + "/a/risba.dwg")
        os.chmod(e, 0o700)
        os.chmod(e + "/a", 0o700)
        self.assertTrue(self.page("browse", path=e)["denied"])
        t = sokol(LINK, "allow", e, lines=["", "d"])                      # Enter means yes for the folder itself: somebody has asked for it
        self.assertIn(f"gledati imena v mapi {e}", t)
        self.assertIn("ne sme gledati: 1", t)
        self.assertEqual([x["name"] for x in self.page("browse", path=e)["items"]], ["a"])
        self.page.save([self.d, TOP + "/Arhiv", e])
        until(lambda: self.sova.files("zaprto") == expected(e), 20)
        old = os.umask(0o077)
        write(e + "/nova/globlje/druga.dwg")
        os.umask(old)
        until(lambda: self.sova.files("zaprto") == expected(e), 10, "a new folder")
        self.assertIn("V redu", sokol(LINK, "allow", e))     # nothing more to give, so no question

    def test_12_folders_are_taken_off(self):
        """On the page; the next setup takes the rights back."""
        self.page.save([TOP + "/Arhiv"])
        t = sokol(self.exe, "setup")
        self.assertIn("Jemljem nazaj pravico", t)
        self.assertNotIn("sokol", acl(HOME))
        for d, _, f in os.walk(TOP + "/Zaprto"):
            for x in [d] + [d + "/" + n for n in f]:
                self.assertNotIn("sokol", acl(x), x)
        self.assertEqual([x["name"] for x in self.page.enter()("get")["folders"]], ["arhiv-star"])

    def test_12b_forgotten_password(self):
        t = sokol(LINK, "password")
        old = Admin(8098).enter()                                         # still good until the code is used
        new = Admin(8098).begin(code_of(t), "novo geslo")
        self.assertEqual(old.raw("get")[0], 401)
        self.assertEqual(len(new("get")["folders"]), 1)
        self.assertEqual(Admin(8098).raw("enter", password="skrivnost")[0], 422)

    def test_12c_from_the_version_before(self):
        """0.3.0 had one file, written by the setup, and asked for everything there. Folders, SOVA, the key, the port and the rights stay."""
        self.page.enter("novo geslo")
        cmd("systemctl", "stop", "sokol")
        own, i = json.loads(pathlib.Path(OWN + "/settings.json").read_text("utf-8")), json.loads(pathlib.Path(DATA + "/install.json").read_text())
        shutil.rmtree(OWN)
        os.remove(DATA + "/install.json")
        with open(DATA + "/settings.json", "w", encoding="utf-8") as f:
            json.dump({k: own[k] for k in ("url", "key", "folders", "inside", "night")} | {"port": 8098, "grants": i["grants"]}, f)
        os.chmod(DATA + "/settings.json", 0o640)
        cmd("chown", "root:sokol", DATA + "/settings.json")
        self.sova.live.clear()
        t = sokol(self.exe, "setup")
        self.assertIn("Posodobljeno", t)
        until(lambda: self.sova.files("arhiv-star") == expected(TOP + "/Arhiv"), 20)
        self.assertFalse(os.path.exists(DATA + "/settings.json"), "the old file with the key is still there")
        self.assertEqual(json.loads(pathlib.Path(DATA + "/install.json").read_text())["grants"], i["grants"])
        self.page.begin(code_of(t))
        self.assertEqual([x["name"] for x in self.page("get")["folders"]], ["arhiv-star"])

    def test_12d_https(self):
        """As the other apps: Caddy with the server's own certificate; together with another app's part of Caddy; plain http stays."""
        name, ip = os.uname().nodename.lower(), address()
        self.page.enter()
        self.assertEqual(self.page("get")["https"], "")
        self.assertEqual(ask(8098, "/ca.crt", None, method="GET")[0], 404)
        t = typed(self.page("get")["httpsCommand"], [])
        for x in (f"https://{name}:8446", f"https://{ip}:8446", f"http://{ip}:8098/ca.crt"):
            self.assertIn(x, t)
        with OPENER.open(f"http://{ip}:8098/ca.crt", timeout=10) as r:
            ca = r.read().decode()
        with OPENER.open(f"http://{ip}/ca.crt", timeout=10) as r:              # where the other apps have it
            self.assertEqual(r.read().decode(), ca)
        me = f"https://{ip}:8446"
        for x in (me, f"https://{name}:8446"):
            self.assertIn("SOKOL", secure(x + "/", ca)[1])
            self.assertEqual(secure(x + "/api/state", ca, {}, {"Origin": x})[0], 200)
        self.assertEqual(secure(me + "/api/state", ca, {}, {"Origin": f"http://{ip}:8446"})[0], 403)
        self.assertEqual(secure(me + "/api/state", ca, {}, {"Origin": "https://example.com"})[0], 403)
        self.assertEqual(self.page("get")["https"], me)
        # who is asking is known also behind Caddy
        self.assertEqual(secure(me + "/api/admin", ca, {"do": "enter", "password": "narobe"}, {"X-Forwarded-For": "10.9.9.9"})[0], 422)
        self.assertIn(f"napačno geslo ali koda (računalnik {ip})", self.log())
        self.assertIn("Varna povezava: https://", sokol(LINK, "status"))
        sokol(LINK, "https", "192.0.2.1", ip)
        self.assertEqual(self.another_computer("https://192.0.2.1:8446"), ("200", "403"))
        # another app had written its own Caddyfile
        mine = "{\n\tlocal_certs\n}\nhttps://" + ip + ":8444 {\n\ttls internal\n\trespond \"SOVA\"\n}\n"
        with open("/etc/caddy/Caddyfile", "w") as f:
            f.write(mine)
        sokol(self.exe, "setup")                                               # an update puts it right
        sokol(LINK, "https")
        with open("/etc/caddy/Caddyfile") as f:
            t = f.read()
        self.assertTrue(t.startswith(mine) and t.count("sokol.caddy") == 1, t)
        self.assertEqual((secure(f"https://{ip}:8444/", ca)[1], secure(me + "/api/state", ca, {})[0]), ("SOVA", 200))
        with open("/etc/caddy/Caddyfile", "a") as f:                           # a mistake of somebody else: nothing is made worse
            f.write("nesmisel {\n")
        self.assertIn("Vse je ostalo, kot je bilo", sokol(LINK, "https", code=1))
        self.assertEqual((secure(f"https://{ip}:8444/", ca)[1], secure(me + "/api/state", ca, {})[0]), ("SOVA", 200))
        with open("/etc/caddy/Caddyfile", "w") as f:
            f.write(t)
        self.assertIn("ni ime ali številka", sokol(LINK, "https", "https://x/", code=1))
        sokol(LINK, "https", "off")
        with open("/etc/caddy/Caddyfile") as f:
            self.assertEqual(f.read().strip(), mine.strip())
        self.assertEqual(secure(f"https://{ip}:8444/", ca)[1], "SOVA")
        self.assertRaises(OSError, secure, me + "/", ca)
        self.assertEqual(ask(8098, "/api/state", {})[0], 200)
        os.remove("/etc/caddy/Caddyfile")
        cmd("systemctl", "stop", "caddy")
        sokol(LINK, "https")                                                   # the uninstall takes it away too

    def test_13_uninstall_leaves_nothing(self):
        """From the installed copy."""
        before = expected(self.d), expected(TOP + "/Arhiv")
        t = sokol(LINK, "uninstall", lines=["d", "d"])
        self.assertIn("SOKOL je odstranjen", t)
        self.nothing_left()
        self.assertEqual(before, (expected(self.d), expected(TOP + "/Arhiv")))

    def nothing_left(self):
        self.assertIsNone(service())
        for p in (PROGRAM, DATA, LOGS, OWN, UNIT, LIMIT, "/etc/caddy/sokol.caddy", "/var/www/sokol-ca"):
            self.assertFalse(os.path.exists(p), p)
        self.assertFalse(os.path.lexists(LINK))
        self.assertRaises(KeyError, pwd.getpwnam, "sokol")
        self.assertIn("could not be found", cmd("systemctl", "status", "sokol", ok=False))
        self.assertNotIn("SOKOL", cmd("ufw", "show", "added", ok=False))

    def test_14_keeping_the_settings(self):
        """Another port because the usual one is taken; uninstall keeps the settings and the password, and the next setup shows no code."""
        e = TOP + "/Javno"
        write(e + "/x.dwg")
        other = socket.socket()
        other.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)     # old connections of SOKOL are still fading away
        other.bind(("0.0.0.0", 8098))
        other.listen()
        t = sokol(self.exe, "setup")
        self.assertIn(":8198/#nastavitve", t)
        page = Admin(8198).begin(code_of(t))
        page.save([e])
        until(lambda: ask(8198, "/api/search", {"q": "x"})[1]["found"] == 1, 10)
        self.assertIn("že uporablja drug program", sokol(self.exe, "setup", "8098", code=1))
        until(lambda: service()[0] == "active", 10, "the old one goes on")
        other.close()
        self.assertIn("ostale v", sokol(self.exe, "uninstall", lines=["d", "n"]))
        self.assertRaises(KeyError, pwd.getpwnam, "sokol")
        self.assertRaises(OSError, ask, 8198, "/api/state", {})
        t = sokol(self.exe, "setup")
        self.assertNotIn("Koda:", t)
        until(lambda: ask(8198, "/api/search", {"q": "x"})[1]["found"] == 1, 10)
        self.assertEqual({os.stat(x).st_uid for x in (LOGS, OWN, OWN + "/settings.json")}, {pwd.getpwnam("sokol").pw_uid})
        Admin(8198).enter()

    def test_15_firewall(self):
        """With ufw switched on, the rules let only the usual company addresses through, and they go away with SOKOL."""
        if not shutil.which("ufw"):
            self.skipTest("no ufw here")
        cmd("ufw", "allow", "22/tcp", "comment", "moje")
        cmd("ufw", "--force", "enable")
        t = sokol(self.exe, "setup", "8098")
        self.assertIn("požarni zid ufw", t)
        rules = [l for l in cmd("ufw", "status").splitlines() if "SOKOL" in l]
        self.assertEqual(len(rules), 3, rules)
        self.assertTrue(all("8098/tcp" in l for l in rules), rules)
        self.assertNotIn("Anywhere", "".join(rules))
        sokol(self.exe, "setup", "8100")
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
