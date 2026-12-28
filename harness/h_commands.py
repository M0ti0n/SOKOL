"""The commands on the server: check, setup, status, uninstall. Usual use as in NAVODILA.md, and the mistakes of somebody who does it for the first time.

The parts from Setup on install and remove the service. Only for a computer that is meant for testing."""
import json, os, random, re, shutil, socket, subprocess, sys, tempfile, threading, time, unittest

from common import CLEAN, EXE, ask, cmd, free_port, note, orders, picture_of_files, powershell, remove, show, understandable, until, write
from console import Screen
from sova import Sova

PROGRAM, DATA = "C:\\Program Files\\Sokol", "C:\\ProgramData\\Sokol"
INSTALLED = PROGRAM + "\\sokol.exe"
KEY = "sova_Preizkus-harness-5c1e"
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
                for c in ("check", "setup", "status", "uninstall"):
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

    def install(self, exe=EXE, code=0, **k):
        r = sokol("setup", lines=["", str(self.port), "", self.d, "", "", "", "d", "d"], exe=exe, **k)
        understandable(self, r[1])
        self.assertEqual(r[0], code)
        return r[1]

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
        # Enter at every question keeps everything
        with open(DATA + "\\settings.json", encoding="utf-8") as f:
            was = json.load(f)
        self.good(sokol("setup", lines=[""] * 9))
        with open(DATA + "\\settings.json", encoding="utf-8") as f:
            self.assertEqual(was, json.load(f))
        self.works()
        # another port: the old one is closed
        old, self.port = self.port, free_port()
        self.good(sokol("setup", lines=["", str(self.port)] + [""] * 8))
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
        """With SOVA: the key is not shown anywhere, SOVA gets only drawings, the status speaks about SOVA; later SOVA is taken away with a minus."""
        sova = Sova(KEY)
        self.addCleanup(lambda: sova.http and sova.off())
        t = self.good(sokol("setup", lines=["", str(self.port), sova.url, KEY, self.d, "", "", "", "", "", "d", "d"]))
        self.assertNotIn(KEY, t)
        until(lambda: len(sova.files("narocila") or ()) == 60, 40, "the drawings are in SOVA")
        self.assertIn("zadnji stik s SOVO", self.good(sokol("status")))
        for d, _, l in os.walk(DATA):
            for n in l:
                with open(os.path.join(d, n), encoding="utf-8", errors="replace") as f:
                    self.assertNotIn(KEY, f.read(), n)
        self.good(sokol("setup", lines=["", "", "-"] + [""] * 7))
        self.assertNotIn("stik s SOVO", self.good(sokol("status")))
        self.works()


class Novice(Setup):
    def test_wrong_answers(self):
        """At every question first everything that people get wrong. Each answer is refused with a hint, and the same question comes again."""
        s = Keys(f'"{EXE}" setup')

        def question(words, wrong, right):
            for a in wrong:
                s.wait(words)
                s.type(a)
            s.wait(words)
            s.type(right)

        question("Vklopim iskanje?", ["mogoče", "1", "da ne"], "D")
        question("Vrata", ["80", "0", "-1", "99999", "osem", "8098,", "80 98"], str(self.port))
        question("Naslov SOVE", ["192.168.1.10", "sova", "www.sova.si", "ftp://sova", "http://sova/stran", "http://", "http://ana:geslo@sova", "http://so va"], "http://127.0.0.1:9")
        question("Ključ iz SOVE", ["geslo", "sova_", "sova_z presledkom", "SOVA_abc", "Bearer sova_abc"], KEY)
        question("Mapa", ["", "Narocila", "D", "Z:\\Ni", self.d + "x", "\\\\streznik\\mapa", "https://drive/mapa", os.path.join(self.d, "2026", "N26-0001 Peskalni stroj", "Cene.xlsx")], f'"{self.d}"')
        question("Kratko ime", ["Naročila", "z presledkom", "VELIKE", "-", "a" * 41], "narocila")
        question("drugih računalnikih", ["Narocila", "C", "streznik\\Narocila", "/mnt/narocila", "http://streznik/Narocila"], "\\\\streznik\\Narocila")
        question("Še ena mapa", [self.d, self.d + "\\2026", self.top], "")
        question("samo iz map s tem imenom", [], "")
        question("Ura nočnega pregleda", ["2", "24:00", "02.00", "ob dveh", "12:60"], "3:30")
        s.wait("Vseeno namestim?")
        s.type("d")
        s.wait("Ga izvedem?")
        s.type("d")
        s.wait("Nameščeno", 200)
        self.assertEqual(s.end(), 0)
        t = s.plain()
        show(t)
        understandable(self, t)
        self.assertNotIn(KEY, t)
        for hint in ("Vpiši d ali n", "vsaj eno mapo", "je omrežna pot", "je datoteka"):
            with self.subTest(hint=hint):
                self.assertIn(hint, t)
        self.assertNotIn("Successfully processed", t)
        self.works()
        with open(DATA + "\\settings.json", encoding="utf-8") as f:
            j = json.load(f)
        self.assertEqual((len(j["folders"]), j["night"], j["folders"][0]["path"]), (1, "03:30", self.d))
        note("Read the whole dialog above as a beginner: does every refusal say what is wrong and what to write instead?")

    def test_only_enter(self):
        """Presses only Enter. It cannot go on without a folder, says so, and installs nothing."""
        s = Keys(f'"{EXE}" setup')
        s.wait("Vklopim iskanje?")
        for _ in range(12):
            s.raw(b"\r")
            time.sleep(0.15)
        t = s.plain()
        show(t)
        self.assertTrue(t.rstrip().endswith("Mapa:"), t[-300:])
        self.assertIn("vsaj eno mapo", t)
        s.raw(b"\x03")
        s.end(20)
        self.nothing()

    def test_interrupted_at_every_question(self):
        """Ctrl+C at each question of a first installation: nothing is left behind."""
        answers = [("Vklopim iskanje?", ""), ("Vrata", str(self.port)), ("Naslov SOVE", ""), ("Mapa", self.d), ("drugih računalnikih", ""), ("Še ena mapa", ""), ("Ura nočnega", "")]
        for stop in range(len(answers)):
            with self.subTest(at=answers[stop][0]):
                s = Keys(f'"{EXE}" setup')
                for q, a in answers[:stop]:
                    s.wait(q)
                    s.type(a)
                s.wait(answers[stop][0])
                s.raw(b"\x03")
                s.end(20)
                understandable(self, s.plain())
                self.nothing()

    def test_interrupted_change(self):
        """SOKOL works. Somebody starts setup again, gets lost and closes it: the old settings hold and the search goes on."""
        self.install()
        self.works()
        with open(DATA + "\\settings.json", "rb") as f:
            was = f.read()
        pid = service()[1]
        s = Keys(f'"{EXE}" setup')
        s.wait("Vklopim iskanje?")
        s.type("n")
        s.wait("Naslov SOVE")
        s.raw(b"\x03")
        s.end(20)
        with open(DATA + "\\settings.json", "rb") as f:
            self.assertEqual(was, f.read())
        self.assertEqual(service(), (4, pid))
        self.works()

    def test_window_closed_in_the_middle(self):
        """The window is closed while setup copies and installs, at a random moment. Running setup once more always repairs it."""
        r = random.Random(SEED)
        print(f"    HARNESS_SEED={SEED}")
        for i in range(5):
            with self.subTest(round=i):
                p = subprocess.Popen([EXE, "setup"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
                threading.Thread(target=lambda: p.stdout.read(), daemon=True).start()
                p.stdin.write("".join(x + "\n" for x in ["", str(self.port), "", self.d, "", "", "", "d", "d"]).encode())
                p.stdin.flush()
                wait = r.random() * 4
                time.sleep(wait)
                p.kill()
                p.wait()
                t = sokol("setup", lines=["", str(self.port), "", self.d, "", "", "", "d", "d"] if not os.path.exists(DATA + "\\settings.json") else [""] * 7 + ["d", "d"])       # seven questions about the settings, then the one about the right to read
                self.good(t)
                self.works(40)
                self.clean()

    def test_two_setups_at_once(self):
        """Two people install at the same time. No crash, and afterwards one of them, or setup once more, leaves a SOKOL that works."""
        l, out = [], []
        for _ in range(2):
            x = threading.Thread(target=lambda: out.append(sokol("setup", lines=["", str(self.port), "", self.d, "", "", "", "d", "d"])))
            x.start()
            l.append(x)
        [x.join() for x in l]
        for r in out:
            understandable(self, r[1])
        self.assertEqual(sorted(r[0] for r in out), [0, 1])
        self.assertTrue(any("že teče v drugem oknu" in r[1] for r in out), "the other one says why it stops")
        if self.found("plosca") != 10:
            self.good(sokol("setup", lines=[""] * 7 + ["d", "d"]))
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
        self.good(sokol("setup", lines=[""] * 9, exe=exe))
        self.works()

    def test_port_is_taken(self):
        """Another program already uses the port. The status says so and says what to do; with another number it works."""
        with socket.socket() as x:
            x.setsockopt(socket.SOL_SOCKET, getattr(socket, "SO_EXCLUSIVEADDRUSE", 0) or socket.SO_REUSEADDR, 1)
            x.bind(("0.0.0.0", self.port))
            x.listen()
            t = self.install()
            until(lambda: "NAPAKA" in sokol("status")[1], 30, "the status tells about the port", 3)
            t = sokol("status")[1]
            self.assertRegex(t, r"NAPAKA: .*" + str(self.port))
            self.assertIn("setup", t)
            self.port = free_port()
            self.good(sokol("setup", lines=["", str(self.port)] + [""] * 8))
            self.works()

    def test_uninstall_by_mistake(self):
        """Types uninstall, gets frightened and presses Enter; answers in English; does it twice."""
        self.install()
        self.good(sokol("uninstall", lines=[""]), 1)
        self.works()
        t = self.good(sokol("uninstall", lines=["yes", "y", "n"]), 1)
        self.assertEqual(t.count("Odstranim SOKOLA"), 3, "an answer that is not understood is asked again")
        self.works()
        self.good(sokol("uninstall", lines=["d", "d"]))
        self.nothing()
        self.assertIn("ni nameščen", self.good(sokol("uninstall", lines=["d", "d"]), 1))
        self.install()                                               # and changes his mind once more
        self.works()

    def test_damaged_settings(self):
        """Somebody has "repaired" the settings file by hand. Status and setup do not crash, and setup repairs it."""
        self.install()
        for name, b in (("empty", b""), ("half", b'{"url": "'), ("text", "nekaj čisto drugega".encode()), ("without folders", b'{"url":"","key":"","port":8098,"inside":[],"night":"02:00","folders":[]}'), ("wrong types", b'{"url":1,"key":2,"port":"x","inside":3,"night":4,"folders":5}')):
            with self.subTest(file=name):
                with open(DATA + "\\settings.json", "wb") as f:
                    f.write(b)
                cmd("sc.exe", "stop", "Sokol", ok=False)
                time.sleep(3)
                cmd("sc.exe", "start", "Sokol", ok=False)
                time.sleep(3)
                r = sokol("status")
                understandable(self, r[1])
                self.assertNotEqual(r[0], 0, "says that all is well")
                r = sokol("setup", lines=["", str(self.port), "", self.d, "", "", "", "d", "d"])
                self.good(r)
                self.works(40)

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
        self.good(sokol("setup", lines=[""] * 9))
        self.assertRegex(cmd("sc.exe", "qc", "Sokol"), r"START_TYPE\s+: 2")
        self.works()

    def test_without_rights(self):
        """An ordinary user, not an administrator, tries every command."""
        out = os.path.join(self.top, "out")
        os.mkdir(out)
        shutil.copy(EXE, os.path.join(out, "sokol.exe"))
        cmd("icacls", self.top, "/grant", "*S-1-5-19:(OI)(CI)M")
        for c in ("setup", "status", "uninstall"):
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
