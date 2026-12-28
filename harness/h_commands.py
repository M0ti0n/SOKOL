"""The commands on the server: check, setup, allow, password, status, uninstall. Usual use as in NAVODILA.md, and the mistakes of somebody who does it for the first time.

The parts from Setup on install and remove the service. Only for a computer that is meant for testing."""
import json, os, random, re, shutil, socket, subprocess, sys, tempfile, threading, time, unittest

from common import CLEAN, EXE, Admin, ask, cmd, free_port, note, orders, picture_of_files, powershell, remove, show, understandable, until, write
from console import Screen
from sova import Sova

PROGRAM, DATA = "C:\\Program Files\\Sokol", "C:\\ProgramData\\Sokol"
INSTALLED = PROGRAM + "\\sokol.exe"
KEY = "sova_Preizkus-harness-5c1e"
PASSWORD = "geslo za preizkus"
CHOSEN, DECIDED = DATA + "\\nastavitve\\settings.json", DATA + "\\install.json"
SEED = int(os.environ.get("HARNESS_SEED") or random.randrange(10**6))


def sokol(*a, lines=None, exe=EXE, cwd=None, timeout=300):
    """(exit code, what is on the screen)"""
    r = subprocess.run([exe, *a], input="".join(x + "\n" for x in lines or ()).encode(), capture_output=True, timeout=timeout, cwd=cwd)
    t = r.stdout.decode("utf-8", "replace") + r.stderr.decode("utf-8", "replace")
    show(f"> sokol {' '.join(a)}   -> {r.returncode}\n{t}")
    return r.returncode, t


def service():
    t = cmd("sc.exe", "queryex", "Sokol", ok=False)
    m = re.search(r"STATE\s+: (\d)", t), re.search(r"PID\s+: (\d+)", t)
    return (int(m[0][1]), int(m[1][1])) if m[0] else None


class Keys(Screen):
    """a real console window in which also single keys can be pressed"""

    def raw(self, b):
        import ctypes
        from ctypes import wintypes as w
        n = w.DWORD()
        ctypes.WinDLL("kernel32").WriteFile(self.i, b, len(b), ctypes.byref(n), None)

    def plain(self):
        return re.sub(r"\x1b\[[0-9;?]*[A-Za-z]|\x1b\][^\x07]*\x07", "", self.text)


class Base(unittest.TestCase):
    def setUp(self):
        self.top = tempfile.mkdtemp(prefix="Preizkus č ", dir="C:\\")
        self.d = os.path.join(self.top, "Naročila")
        self.count = orders(self.d)
        self.addCleanup(remove, self.top)

    def good(self, r, code=0):
        understandable(self, r[1])
        if code is not None:
            self.assertEqual(r[0], code, r[1])
        return r[1]


class Help(Base):
    def test_help(self):
        """Without a word, or with what people usually try: a short help with all four commands."""
        for a in ([], ["help"], ["--help"], ["-h"], ["/?"], ["HELP"]):
            with self.subTest(typed=a):
                t = self.good(sokol(*a))
                for c in ("check", "setup", "status", "allow", "password", "uninstall"):
                    self.assertIn(c, t)

    def test_wrong_command(self):
        """A typing mistake: the help, and an exit code that a script notices. Nothing else happens."""
        for a in (["instal"], ["stauts"], ["-setup"], ["namesti"], ["sokol", "setup"], [""], ["č"]):
            with self.subTest(typed=a):
                r = sokol(*a)
                understandable(self, r[1])
                self.assertIn("sokol setup", r[1])
                if a != [""]:
                    self.assertNotEqual(r[0], 0)
        for a, meant in (("instal", "setup"), ("stauts", "status"), ("namesti", "setup"), ("uninstal", "uninstall")):
            with self.subTest(typed=a):
                self.assertIn(f"»{a}« ni. Misliš »sokol {meant}«?", sokol(a)[1])
        self.assertIsNone(service())

    def test_inner_commands(self):
        """The two commands that are not for people, typed by curiosity: an answer, no crash, no waiting for ever."""
        self.assertNotEqual(self.good(sokol("service", timeout=60), None).strip(), "")
        r = sokol("console", timeout=60)
        understandable(self, r[1])

    def test_not_installed(self):
        """status and uninstall when SOKOL is not installed: say so, and say what to do."""
        self.assertIn("setup", self.good(sokol("status"), 1))
        self.assertIn("ni nameščen", self.good(sokol("uninstall"), 1))


class Check(Base):
    def test_usual(self):
        """The first try from the guide. The numbers are right, and no file is changed."""
        was = picture_of_files(self.d)
        t = self.good(sokol("check", self.d))
        self.assertIn(f"datotek: {self.count}, od tega risb: 60,", t)
        self.assertRegex(t, r"\.dwg\s+30\b")
        self.assertIn("Nič ni bilo poslano", t)
        self.assertEqual(was, picture_of_files(self.d))
        self.assertIsNone(service())
        self.assertFalse(os.path.exists(DATA))

    def test_same_folder_written_differently(self):
        """What people type or paste for the same folder."""
        for p in (self.d + "\\", self.d.replace("\\", "/"), self.d.upper(), self.d + "\\.", self.d + "\\2026\\.."):
            with self.subTest(typed=p):
                self.assertIn(f"datotek: {self.count},", self.good(sokol("check", p)))
        with self.subTest(typed="."):
            r = subprocess.run([EXE, "check", "."], capture_output=True, cwd=self.d)
            self.assertIn(f"datotek: {self.count},", r.stdout.decode("utf-8"))

    def test_quote_after_a_backslash(self):
        """In PowerShell "C:\\folder name\\" with a backslash before the last quote reaches a program damaged. Common, because Tab completes it like this."""
        r = subprocess.run(["powershell", "-NoProfile", "-Command", f"[Console]::OutputEncoding = [Text.Encoding]::UTF8; & '{EXE}' check '{self.d}\\'"], capture_output=True, env=CLEAN)
        t = r.stdout.decode("utf-8", "replace") + r.stderr.decode("utf-8", "replace")
        show(t)
        understandable(self, t)
        self.assertIn(f"datotek: {self.count},", t, "the folder is there, but was not understood")

    def test_mistakes(self):
        """Folders that do not exist and things that are no folder."""
        f = os.path.join(self.d, "datoteka.dwg")
        write(f)
        for p in (self.d + "x", f, "Z:\\Narocila", "C:\\a|b", "\\\\ni-strežnika\\mapa", "http://streznik/mapa", "*", "C:\\" + "a" * 400):
            with self.subTest(typed=p[:60]):
                t = self.good(sokol("check", p, timeout=90), 1)
                self.assertNotIn("datotek:", t)

    def test_empty_folder(self):
        """An empty folder is not an error of the program."""
        d = os.path.join(self.top, "prazna")
        os.mkdir(d)
        note("check of an empty folder says: " + self.good(sokol("check", d), None))

    def test_asks_for_the_folder(self):
        """Without a folder it asks. Typed in a real console, with č."""
        s = Keys(f'"{EXE}" check')
        s.wait("Mapa")
        s.type(self.d)
        s.wait("Nič ni bilo poslano")
        self.assertEqual(s.end(), 0)
        self.assertIn(f"datotek: {self.count},", s.plain())

    def test_interrupted(self):
        """Ctrl+C while it works: it ends at once."""
        s = Keys(f'"{EXE}" check C:\\')
        s.wait("Pregledujem")
        time.sleep(0.7)
        s.raw(b"\x03")
        t = time.time()
        s.end(20)
        self.assertLess(time.time() - t, 10)
        understandable(self, s.plain())


class Setup(Base):
    """From here on the service is really installed."""

    @classmethod
    def setUpClass(cls):
        if service() or os.path.exists(DATA):
            raise unittest.SkipTest("SOKOL is installed on this computer: these cases would remove it")

    def setUp(self):
        super().setUp()
        self.addCleanup(self.clean)
        self.port = free_port() if free_port() >= 1024 else 18098

    def clean(self):
        if service() or os.path.exists(DATA) or os.path.exists(PROGRAM):
            sokol("uninstall", lines=["d", "d"])
        cmd("sc.exe", "stop", "Sokol", ok=False)
        cmd("sc.exe", "delete", "Sokol", ok=False)
        for d in (PROGRAM, DATA):                                     # by force: what one case leaves behind must not spoil the next one
            cmd("attrib", "-R", d + "\\*", "/S", "/D", ok=False)
            for _ in range(10):
                shutil.rmtree(d, ignore_errors=True)
                if not os.path.exists(d):
                    break
                time.sleep(1)

    def install(self, exe=EXE):
        """as the guide says: the command, the code and a password on the page, a folder, and the command that the page shows when the service may not see it"""
        t = self.good(sokol("setup", str(self.port), exe=exe))
        self.page = Admin(self.port).begin(self.code(t), PASSWORD)
        self.choose()
        return t

    def code(self, t):
        m = re.search(r"Koda:\s+(\S+)", t)
        self.assertTrue(m, "there is no code on the screen")
        return m[1]

    def choose(self, **more):
        if self.page("browse", path=self.d)["denied"]:
            self.good(sokol("allow", self.d, lines=["d", "d"]))
        return self.page.save([self.d], **more)

    def chosen(self):
        with open(CHOSEN, encoding="utf-8") as f:
            return json.load(f)

    def works(self, seconds=30):
        until(lambda: self.found("plosca") == 10, seconds, "the search answers")

    def found(self, words, port=None):
        try:
            return ask(port or self.port, "/api/search", {"q": words, "limit": 1})[1]["found"]
        except (OSError, TypeError):
            return -1

    def nothing(self):
        self.assertIsNone(service())
        self.assertFalse(os.path.exists(PROGRAM), PROGRAM)
        self.assertFalse(os.path.exists(DATA), DATA)


class Usual(Setup):
    def test_whole_life(self):
        """Install, look, change, update, remove: exactly in the order of the guide."""
        t = self.install()
        self.assertIn("Nameščeno", t)
        self.works()
        t = self.good(sokol("status", exe=INSTALLED))
        self.assertIn("Iskanje dela", t)
        self.assertNotIn("NAPAKA", t)
        self.assertIn(os.environ["COMPUTERNAME"], t)
        # once more: it asks nothing and keeps everything
        was = self.chosen()
        t = self.good(sokol("setup"))
        self.assertNotIn("Koda:", t)
        self.assertEqual(was, self.chosen())
        self.works()
        # another port: the old one is closed
        old, self.port = self.port, free_port()
        self.good(sokol("setup", str(self.port)))
        self.works()
        self.assertEqual(self.found("plosca", old), -1)
        # away, with the copy that is installed
        was = picture_of_files(self.d)
        self.good(sokol("uninstall", lines=["d", "d"], exe=INSTALLED))
        self.nothing()
        self.assertEqual(was, picture_of_files(self.d))
        self.assertNotIn("SOKOL", cmd("netsh", "advfirewall", "firewall", "show", "rule", "name=all"))
        self.assertNotIn("Sokol", cmd("icacls", self.d))

    def test_with_sova(self):
        """With SOVA: the key is not shown anywhere, SOVA gets only drawings, the status speaks about SOVA; later SOVA is taken away on the page."""
        sova = Sova(KEY)
        self.addCleanup(lambda: sova.http and sova.off())
        self.install()
        self.page("sova", url=sova.url, key=KEY)
        self.assertNotIn(KEY, json.dumps(self.page.save(url=sova.url, key=KEY)))
        until(lambda: len(sova.files("narocila") or ()) == 60, 40, "the drawings are in SOVA")
        until(lambda: "zadnji stik s SOVO" in self.good(sokol("status"), None), 10, "the status speaks about SOVA", 1)
        for d, _, l in os.walk(DATA):
            for n in l:
                with open(os.path.join(d, n), encoding="utf-8", errors="replace") as f:
                    self.assertNotIn(KEY, f.read(), n)
        self.page.save(url="")
        time.sleep(3)
        self.assertNotIn("stik s SOVO", self.good(sokol("status")))
        self.works()


class Novice(Setup):
    def test_wrong_answers(self):
        """At every field of the settings everything that people get wrong. Each answer is refused with a hint in Slovenian, and nothing is changed by it."""
        self.install()
        was = self.chosen()
        fine = {"url": "http://127.0.0.1:9", "key": KEY, "night": "3:30", "inside": ["RISBE"], "folders": [{"path": self.d, "name": "narocila", "share": "\\\\streznik\\Narocila"}]}
        folder = lambda **k: {"folders": [{**fine["folders"][0], **k}]}
        for what, wrong in (("url", [{"url": x} for x in ("192.168.1.10", "sova", "www.sova.si", "ftp://sova", "http://sova/stran", "http://", "http://ana:geslo@sova", "http://so va")]),
                            ("key", [{"key": x} for x in ("", "geslo", "sova_", "sova_z presledkom", "SOVA_abc", "Bearer sova_abc")]),
                            ("path", [folder(path=x) for x in ("", "Narocila", "D", "Z:\\Ni", self.d + "x", "\\\\streznik\\mapa", "https://drive/mapa", os.path.join(self.d, "2026", "N26-0001 Peskalni stroj", "Cene.xlsx"))]),
                            ("name", [folder(name=x) for x in ("Naročila", "z presledkom", "VELIKE", "-", "a" * 41)]),
                            ("share", [folder(share=x) for x in ("Narocila", "C", "streznik\\Narocila", "/mnt/narocila", "http://streznik/Narocila")]),
                            ("two folders", [{"folders": [{"path": self.d}, {"path": x}]} for x in (self.d, self.d + "\\2026", self.top)]),
                            ("night", [{"night": x} for x in ("2", "24:00", "02.00", "ob dveh", "12:60", "")])):
            for x in wrong:
                with self.subTest(field=what, typed=x):
                    code, a = self.page.raw("save", **{**fine, **x})
                    show(f"{what}: {json.dumps(x, ensure_ascii=False)} -> {a and a.get('error')}")
                    self.assertEqual(code, 422)
                    understandable(self, a["error"])
        self.assertEqual(was, self.chosen())
        self.page("save", **fine)
        self.assertEqual((len(self.chosen()["folders"]), self.chosen()["night"]), (1, "03:30"))
        self.works()
        note("Read the refusals above as a beginner: does every one say what is wrong and what to write instead?")

    def test_wrong_words_after_a_command(self):
        """setup with something that is no port, allow with a folder that is not there or is a file."""
        for a in ("80", "0", "-1", "99999", "osem", "80 98"):
            with self.subTest(port=a):
                self.assertIn("1024", self.good(sokol("setup", a), 1))
        self.nothing()
        self.assertIn("ni nameščen", self.good(sokol("allow", self.d), 1))
        self.assertIn("ni nameščen", self.good(sokol("password"), 1))
        self.install()
        for a in ("Narocila", self.d + "x", "\\\\streznik\\mapa", os.path.join(self.d, "2026", "N26-0001 Peskalni stroj", "Cene.xlsx")):
            with self.subTest(folder=a):
                self.good(sokol("allow", a), 1)
        self.works()

    def test_code_and_password(self):
        """The code is typed with small letters and without the line; used twice; a short password; forgotten; guessed."""
        t = self.good(sokol("setup", str(self.port)))
        page, code = Admin(self.port), self.code(t)
        for c, p in (("", PASSWORD), ("AAAAA-AAAAA", PASSWORD), (code, "abc"), (code, "")):
            self.assertEqual(page.raw("begin", code=c, password=p)[0], 422, (c, p))
        page.begin(code.lower().replace("-", ""), PASSWORD)
        self.assertEqual(page.raw("begin", code=code, password=PASSWORD)[0], 422)
        new = self.code(self.good(sokol("password")))
        Admin(self.port).begin(new, "novo geslo")
        self.assertEqual(page.raw("get")[0], 401, "whoever was signed in before has to sign in again")
        said = [page.raw("enter", password=f"ugibam {i}")[1]["error"] for i in range(7)]
        show("\n".join(said))
        self.assertIn("Počakaj", said[-1])

    def test_window_closed_in_the_middle(self):
        """The window is closed while setup copies and installs, at a random moment. Running setup once more always repairs it."""
        r = random.Random(SEED)
        print(f"    HARNESS_SEED={SEED}")
        for i in range(5):
            with self.subTest(round=i):
                p = subprocess.Popen([EXE, "setup", str(self.port)], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
                threading.Thread(target=lambda: p.stdout.read(), daemon=True).start()
                wait = r.random() * 4
                time.sleep(wait)
                p.kill()
                p.wait()
                self.install()
                self.works(40)
                self.clean()

    def test_two_setups_at_once(self):
        """Two people install at the same time. No crash, and afterwards one of them, or setup once more, leaves a SOKOL that works."""
        l, out = [], []
        for _ in range(2):
            x = threading.Thread(target=lambda: out.append(sokol("setup", str(self.port))))
            x.start()
            l.append(x)
        [x.join() for x in l]
        for r in out:
            understandable(self, r[1])
        self.assertEqual(sorted(r[0] for r in out), [0, 1])
        self.assertTrue(any("že teče v drugem oknu" in r[1] for r in out), "the other one says why it stops")
        self.page = Admin(self.port).begin(self.code(max((r[1] for r in out), key=len)), PASSWORD)
        self.choose()
        self.works()

    def test_started_from_strange_places(self):
        """The file is called "sokol (1).exe" after a second download, lies in a folder with č and spaces, or on a network share."""
        d = os.path.join(self.top, "Prenosi čšž (novo)")
        os.mkdir(d)
        exe = os.path.join(d, "sokol (1).exe")
        shutil.copy(EXE, exe)
        cmd("net", "share", "HarnessExe=" + d)
        self.addCleanup(cmd, "net", "share", "HarnessExe", "/delete", "/y", ok=False)
        for x in (exe, f"\\\\{os.environ['COMPUTERNAME']}\\HarnessExe\\sokol (1).exe"):
            with self.subTest(start=x):
                self.install(exe=x)
                self.works()
                self.install_again(x)
                self.clean()
                self.nothing()

    def test_program_is_read_only(self):
        """The downloaded file has the property "read-only", as after copying from a CD or some network drives. Installing, updating and removing work as usual."""
        exe = os.path.join(self.top, "sokol.exe")
        shutil.copy(EXE, exe)
        os.chmod(exe, 0o444)
        self.addCleanup(os.chmod, exe, 0o666)
        self.install(exe=exe)
        self.works()
        with self.subTest(what="setup once more"):
            self.install_again(exe)
        with self.subTest(what="uninstall"):
            self.good(sokol("uninstall", lines=["d", "d"]))
            self.nothing()

    def install_again(self, exe):
        self.good(sokol("setup", exe=exe))
        self.works()

    def test_port_is_taken(self):
        """Another program already uses the port. Setup says so before it changes anything; later the status says so."""
        with socket.socket() as x:
            x.setsockopt(socket.SOL_SOCKET, getattr(socket, "SO_EXCLUSIVEADDRUSE", 0) or socket.SO_REUSEADDR, 1)
            x.bind(("0.0.0.0", self.port))
            x.listen()
            t = self.good(sokol("setup", str(self.port)), 1)
            self.assertIn(str(self.port), t)
            self.assertIn("setup", t)
            self.nothing()
            taken, self.port = self.port, free_port()
            self.install()
            self.works()

    def test_uninstall_by_mistake(self):
        """Types uninstall, gets frightened and presses Enter; answers something else; does it twice."""
        self.install()
        self.good(sokol("uninstall", lines=[""]), 1)
        self.works()
        t = self.good(sokol("uninstall", lines=["mogoče", "x", "n"]), 1)
        self.assertEqual(t.count("Odstranim SOKOLA"), 3, "an answer that is not understood is asked again")
        self.works()
        self.good(sokol("uninstall", lines=["d", "d"]))
        self.nothing()
        self.assertIn("ni nameščen", self.good(sokol("uninstall", lines=["d", "d"]), 1))
        self.install()                                               # and changes his mind once more
        self.works()

    def test_damaged_settings(self):
        """Somebody has "repaired" a file by hand. Status and setup do not crash; the service takes the settings before, and setup repairs the rest."""
        self.install()
        self.choose()                                                 # twice, so that there are "the settings before"
        broken = (("empty", b""), ("half", b'{"url": "'), ("text", "nekaj čisto drugega".encode()), ("wrong types", b'{"url":1,"key":2,"port":"x","inside":3,"night":4,"folders":5,"code":6,"grants":7}'))
        for file in (CHOSEN, DECIDED):
            with open(file, "rb") as f:
                was = f.read()
            for name, b in broken:
                with self.subTest(file=os.path.basename(file), how=name):
                    cmd("sc.exe", "stop", "Sokol", ok=False)
                    time.sleep(3)
                    with open(file, "wb") as f:
                        f.write(b)
                    cmd("sc.exe", "start", "Sokol", ok=False)
                    time.sleep(4)
                    r = sokol("status")
                    understandable(self, r[1])
                    if file == CHOSEN:
                        self.works()
                    else:
                        self.assertNotEqual(r[0], 0, "says that all is well")
                        self.good(sokol("setup", str(self.port)))
                        self.works(40)
                    with open(file, "wb") as f:
                        f.write(was)

    def test_service_played_with(self):
        """Somebody stops or disables the service in Windows' own window, or ends the process. The status tells how to go on."""
        self.install()
        cmd("sc.exe", "stop", "Sokol")
        until(lambda: service()[0] == 1, 20)
        t = self.good(sokol("status"), 1)
        self.assertIn("Start-Service Sokol", t)
        powershell("Start-Service Sokol")                             # the command from the message
        self.works()
        cmd("sc.exe", "config", "Sokol", "start=", "disabled")
        cmd("sc.exe", "stop", "Sokol")
        until(lambda: service()[0] == 1, 20)
        self.good(sokol("status"), 1)
        self.good(sokol("setup"))
        self.assertRegex(cmd("sc.exe", "qc", "Sokol"), r"START_TYPE\s+: 2")
        self.works()

    def test_without_rights(self):
        """An ordinary user, not an administrator, tries every command."""
        out = os.path.join(self.top, "out")
        os.mkdir(out)
        shutil.copy(EXE, os.path.join(out, "sokol.exe"))
        cmd("icacls", self.top, "/grant", "*S-1-5-19:(OI)(CI)M")
        for c in ("setup", "status", "uninstall", "allow", "password"):
            with self.subTest(command=c):
                f = os.path.join(out, c + ".txt")
                bat = os.path.join(out, c + ".cmd")
                with open(bat, "w") as x:
                    x.write(f'@"%~dp0sokol.exe" {c} > "%~dp0{c}.txt" 2>&1\n@echo end > "%~dp0{c}.end"\n')
                cmd("schtasks", "/create", "/f", "/tn", "SokolHarness", "/sc", "once", "/st", "00:00", "/ru", "NT AUTHORITY\\LOCAL SERVICE", "/tr", f'"{bat}"')
                try:
                    cmd("schtasks", "/run", "/tn", "SokolHarness")
                    until(lambda: os.path.exists(os.path.join(out, c + ".end")), 40, "the command ends", 0.5)
                finally:
                    cmd("schtasks", "/delete", "/f", "/tn", "SokolHarness")
                with open(f, encoding="utf-8", errors="replace") as x:
                    t = x.read()
                show(t)
                understandable(self, t)
                self.assertIn("Zaženi kot skrbnik", t)
        self.assertIsNone(service())


if __name__ == "__main__":
    unittest.main(verbosity=2)
