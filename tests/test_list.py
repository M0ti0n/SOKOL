"""Tests 1 to 10 and 13 of docs/PLAN.md: the list, the notices and the sending. Run: python tests/test_list.py

SOKOL_EXE is the program. SOKOL_SEED and SOKOL_MINUTES are for the random work."""
import ctypes, os, random, signal, subprocess, sys, tempfile, threading, time, unittest
from datetime import datetime, timedelta

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from helper import WINDOWS, Sokol, difference, expected, raw, remove, same, until, write
from sova import Sova

KEY = "sova_Zelo-Skrivno-9f3b1c7e"
SEED = int(os.environ.get("SOKOL_SEED") or random.randrange(10**9))
MINUTES = float(os.environ.get("SOKOL_MINUTES") or 4)
only_windows = unittest.skipUnless(WINDOWS, "only on Windows")


def suspend(p, on):
    if not WINDOWS:
        os.kill(p.pid, signal.SIGSTOP if on else signal.SIGCONT)
        return
    h = ctypes.windll.kernel32.OpenProcess(0x800, False, p.pid)
    (ctypes.windll.ntdll.NtSuspendProcess if on else ctypes.windll.ntdll.NtResumeProcess)(ctypes.c_void_p(h))
    ctypes.windll.kernel32.CloseHandle(h)


def run(*a, ok=True):
    r = subprocess.run(a, capture_output=True)
    if ok and r.returncode:
        raise AssertionError(f"{a}: {r.stdout} {r.stderr}")
    return r


class Base(unittest.TestCase):
    def setUp(self):
        self.top = os.path.realpath(tempfile.mkdtemp(prefix="sokol-test-"))
        self.d = os.path.join(self.top, "Narocila")
        os.mkdir(self.d)
        self.sova, self.programs, self.want_errors = Sova(KEY), [], False
        self.addCleanup(self.clean)

    def clean(self):
        for p in self.programs:
            p.stop()
            self.assertNotIn(KEY, p.log() + repr(p.status()), "the key is in a log")           # test 13
            self.assertNotIn("Nepričakovana", p.log())
        if self.sova.http:
            self.sova.off()
        if not self.want_errors:
            self.assertEqual(self.sova.errors, [])
        self.assertLessEqual(self.sova.biggest, 500_000)
        remove(self.top)

    def p(self, *a):
        return os.path.join(self.d, *a)

    def go(self, **k):
        s = Sokol(self.d, k.pop("url", self.sova.url), key=k.pop("key", KEY), **k)
        self.programs.append(s)
        return s

    def ready(self, **k):
        s = self.go(**k)
        same(self.sova, self.d, 30)
        return s

    def files(self):
        return self.sova.files("narocila")

    def removed(self, since=0):
        return [h for h in self.sova.history if h[2] in ("del", "deldir") and h[0] >= since]


class Rules(Base):
    """1. The list matches the folder; every rule by itself."""

    def test_rules(self):
        yes = ["a.dwg", "b.DXF", "x/c.step", "x/d.Stp", "o/RISBE/1.pdf", "o/RISBE/2.PNG", "o/RISBE/3.jpg", "o/RISBE/4.jpeg", "o/RISBE/5.tif", "o/RISBE/6.TIFF", "o/RISBE/PDF/globoko/7.pdf", "o/RISBE/8.dwg",
               "o/risbe 2/r.dwg", "two.dots.dwg", "x.y/e.dwg"] + (["p/risbe/9.pdf", "p2/Risbe/9.pdf"])
        no = ["ponudba.pdf", "o/pogodba.pdf", "o/slika.jpg", "o/risbe 2/10.pdf", "o/MOJE RISBE/11.pdf", "o/RISBE/12.txt", "o/RISBE/13.bak", "o/RISBE/14.dwl", "15.doc", "dwg", ".dwg",
              "~x.dwg", "o/RISBE/~$y.pdf", ".z.dwg", ".git/a.dwg", "~tmp/b.dwg", "$RECYCLE.BIN/c.dwg", "$Recycle.Bin/d.dwg", "System Volume Information/e.dwg", "f.dwg.tmp"]
        for f in yes + no:
            write(self.p(*f.split("/")), "x" * len(f))
        os.mkdir(self.p("mapa.dwg"))                                   # a folder with the name of a drawing
        self.go()
        until(lambda: self.files() is not None, 20)
        got = self.files()
        for f in yes:
            with self.subTest(yes=f):
                self.assertIn(f, got)
                self.assertEqual(got[f][0], len(f))
        for f in no + ["mapa.dwg"]:
            with self.subTest(no=f):
                self.assertNotIn(f, got)
        self.assertEqual(got, expected(self.d))
        # the same names, now as changes
        for f in no:
            write(self.p(*f.split("/")), "again")
        write(self.p("end.dwg"))
        until(lambda: "end.dwg" in self.files(), 10)
        self.assertEqual({k for k in self.files() if k in no}, set())

    def test_other_names_for_risbe(self):
        for f in ("a/RISBE/1.pdf", "a/Načrti/2.pdf", "a/NAČRTI/3.pdf", "a/x/4.pdf"):
            write(self.p(*f.split("/")))
        self.go(inside=("RISBE", "načrti"))
        until(lambda: self.files() is not None, 20)
        self.assertEqual({k.split("/")[-1] for k in self.files()}, {"1.pdf", "2.pdf", "3.pdf"})

    def test_two_folders(self):
        e = os.path.join(self.top, "Arhiv")
        write(os.path.join(e, "1.dwg"))
        write(self.p("2.dwg"))
        self.go(roots={"narocila": self.d, "arhiv": e})
        until(lambda: self.sova.files("narocila") and self.sova.files("arhiv"), 20)
        self.assertEqual((list(self.sova.files("narocila")), list(self.sova.files("arhiv"))), (["2.dwg"], ["1.dwg"]))
        self.assertEqual(self.sova.together, 1, "one request at a time")

    @only_windows
    def test_hidden_system_and_links(self):
        for f in ("ok.dwg", "h.dwg", "s.dwg", "H/x.dwg", "S/x.dwg", "real/x.dwg"):
            write(self.p(*f.split("/")))
        outside = os.path.join(self.top, "zunaj")
        write(os.path.join(outside, "z.dwg"))
        run("attrib", "+h", self.p("h.dwg"))
        run("attrib", "+s", self.p("s.dwg"))
        run("attrib", "+h", self.p("H"))
        run("attrib", "+s", self.p("S"))
        run("cmd", "/c", "mklink", "/J", self.p("junction"), outside)
        run("cmd", "/c", "mklink", "/J", self.p("circle"), self.d)
        run("cmd", "/c", "mklink", "/D", self.p("symlink"), outside)
        run("cmd", "/c", "mklink", self.p("filelink.dwg"), os.path.join(outside, "z.dwg"))
        self.go()
        until(lambda: self.files() is not None, 20)
        self.assertEqual(set(self.files()), {"ok.dwg", "real/x.dwg"})
        run("attrib", "-h", self.p("H"))                               # and as changes
        run("attrib", "+h", self.p("real"))
        until(lambda: set(self.files()) == {"ok.dwg", "H/x.dwg"}, 10, "hidden folder")

    @only_windows
    def test_deduplicated_file(self):
        """On a volume with data deduplication every older file has a "reparse point", like a link. It is still an ordinary drawing."""
        write(self.p("dedup.dwg"), "x" * 100)
        k = ctypes.WinDLL("kernel32", use_last_error=True)
        k.CreateFileW.restype = ctypes.c_void_p
        h = k.CreateFileW(self.p("dedup.dwg"), 0x40000000, 0, None, 3, 0x02200000, None)
        data = b"SOKOL test"
        # a tag that is not a link and not Microsoft's, with its GUID
        buffer = (0x00000042).to_bytes(4, "little") + len(data).to_bytes(2, "little") + b"\0\0" + bytes(range(16)) + data
        n = ctypes.c_ulong()
        self.assertTrue(k.DeviceIoControl(ctypes.c_void_p(h), 0x900A4, buffer, len(buffer), None, 0, ctypes.byref(n), None), ctypes.get_last_error())
        k.CloseHandle(ctypes.c_void_p(h))
        self.assertTrue(os.lstat(self.p("dedup.dwg")).st_file_attributes & 0x400)
        self.go()
        until(lambda: self.files() is not None, 20)
        self.assertEqual(list(self.files()), ["dedup.dwg"])

    @only_windows
    def test_files_are_never_opened(self):
        """Files that nobody else may open, and files that this account may not read, are on the list all the same."""
        write(self.p("zaklenjena.dwg"), "xyz")
        write(self.p("prepovedana.dwg"), "xyz")
        run("icacls", self.p("prepovedana.dwg"), "/deny", "*S-1-1-0:(RD)")
        k = ctypes.WinDLL("kernel32")
        k.CreateFileW.restype = ctypes.c_void_p
        h = k.CreateFileW(self.p("zaklenjena.dwg"), 0x80000000, 0, None, 3, 0, None)
        try:
            self.go()
            until(lambda: self.files() is not None, 20)
            self.assertEqual({p: v[0] for p, v in self.files().items()}, {"zaklenjena.dwg": 3, "prepovedana.dwg": 3})
        finally:
            k.CloseHandle(ctypes.c_void_p(h))
            run("icacls", self.p("prepovedana.dwg"), "/remove:d", "*S-1-1-0")


class Changes(Base):
    """2., 3., 4. and 7."""

    def quick(self, what, why):
        t = until(what, 5, why)
        print(f"    {why}: {t:.1f} s")

    def test_one_file(self):
        write(self.p("N26-0001 Stroj", "RISBE", "a.dwg"))
        self.ready()
        r = self.p("N26-0001 Stroj", "RISBE")
        n = "N26-0001 Stroj/RISBE/"
        write(os.path.join(r, "nova.dwg"), "12")
        self.quick(lambda: self.files()[n + "nova.dwg"][0] == 2, "new")
        write(os.path.join(r, "nova.dwg"), "12345")
        self.quick(lambda: self.files()[n + "nova.dwg"][0] == 5, "changed")
        os.rename(os.path.join(r, "nova.dwg"), os.path.join(r, "druga.dwg"))
        self.quick(lambda: n + "druga.dwg" in self.files() and n + "nova.dwg" not in self.files(), "renamed")
        os.rename(os.path.join(r, "druga.dwg"), os.path.join(r, "DRUGA.dwg"))
        self.quick(lambda: n + "DRUGA.dwg" in self.files() and n + "druga.dwg" not in self.files(), "other case")
        os.rename(os.path.join(r, "DRUGA.dwg"), self.p("DRUGA.dwg"))
        self.quick(lambda: "DRUGA.dwg" in self.files() and n + "DRUGA.dwg" not in self.files(), "moved")
        os.remove(self.p("DRUGA.dwg"))
        self.quick(lambda: "DRUGA.dwg" not in self.files(), "deleted")
        os.utime(os.path.join(r, "a.dwg"), (1_000_000_000, 1_000_000_000))
        self.quick(lambda: self.files()[n + "a.dwg"][1] == "2001-09-09T01:46:40Z", "time")
        write(os.path.join(r, "b.tmp"))
        os.rename(os.path.join(r, "b.tmp"), os.path.join(r, "b.dwg"))
        self.quick(lambda: n + "b.dwg" in self.files(), "becomes a drawing")
        os.rename(os.path.join(r, "b.dwg"), os.path.join(r, "b.bak"))
        self.quick(lambda: n + "b.dwg" not in self.files(), "is no drawing any more")
        self.assertEqual(self.files(), expected(self.d))

    def test_risbe_comes_and_goes(self):
        for i in range(20):
            write(self.p("N1", "mapa", "sub", f"{i}.pdf"))
        write(self.p("N1", "mapa", "a.dwg"))
        self.ready()
        self.assertEqual(len(self.files()), 1)
        os.rename(self.p("N1", "mapa"), self.p("N1", "RISBE"))
        self.quick(lambda: len(self.files()) == 21, "becomes RISBE")
        os.rename(self.p("N1", "RISBE"), self.p("N1", "drugo"))
        self.quick(lambda: set(self.files()) == {"N1/drugo/a.dwg"}, "stops being RISBE")

    def test_folder_of_1000(self):
        for i in range(1000):
            write(self.p("2026", "N26-0001 Stroj", "RISBE", f"sklop {i % 10}", f"{i}.dwg"))
            write(os.path.join(self.top, "drugje", "RISBE", f"{i}.pdf"))
        self.ready()
        a, b = self.p("2026", "N26-0001 Stroj"), self.p("2026", "N26-0001 Peč")
        os.rename(a, b)
        self.quick(lambda: sum(k.startswith("2026/N26-0001 Peč/") for k in self.files()) == 1000 == len(self.files()), "renamed")
        os.rename(os.path.join(self.top, "drugje"), self.p("2026", "N26-0002"))
        self.quick(lambda: len(self.files()) == 2000, "moved in")
        os.rename(b, os.path.join(self.top, "ven"))
        self.quick(lambda: len(self.files()) == 1000, "moved out")
        remove(self.p("2026", "N26-0002"))
        write(self.p("ostane.dwg"))
        self.quick(lambda: set(self.files()) == {"ostane.dwg"}, "deleted")
        self.assertEqual(self.files(), expected(self.d))
        self.assertLess(self.sova.took["start"], 2, "one whole list is enough")

    def test_saving_like_cad(self):
        names = [f"RISBE/{i}.dwg" for i in range(5)]
        for n in names:
            write(self.p(*n.split("/")), "old")
        self.ready()
        t0 = time.time()

        def save(i, pause):
            f = self.p("RISBE", f"{i}.dwg")
            tmp, bak = self.p("RISBE", f"~sav{i}.tmp"), self.p("RISBE", f"{i}.bak")
            nap = lambda: time.sleep(pause)
            if i == 0:      # write another file, delete the old one, rename
                write(tmp, "new 0"); nap(); os.remove(f); nap(); os.rename(tmp, f)
            elif i == 1:    # the old one becomes .bak
                write(tmp, "new 1"); nap(); os.replace(f, bak); nap(); os.rename(tmp, f)
            elif i == 2:    # delete and write directly
                os.remove(f); nap(); write(f, "new"); nap(); write(f, "new 2")
            elif i == 3:    # empty first, then in parts
                write(f, ""); nap(); write(f, "new"); nap(); write(f, "new 3")
            else:           # replaced in one step
                write(tmp, "new 4"); nap(); os.replace(tmp, f)

        for pause in (0, 0.3, 1.2):
            l = [threading.Thread(target=save, args=(i, pause)) for i in range(5)]
            [t.start() for t in l]
            [t.join() for t in l]
            same(self.sova, self.d, 8)
        self.assertEqual(self.removed(t0), [], "a drawing was missing while it was saved")

    def test_changes_during_the_first_list(self):
        for i in range(20_000):
            write(self.p(f"{i % 200}", f"{i}.dwg"))
        stop, r = threading.Event(), random.Random(SEED)

        def work():
            i = 0
            while not stop.is_set():
                i += 1
                write(self.p(f"{r.randrange(200)}", f"n{i}.dwg"))
                try:
                    os.remove(self.p(f"{r.randrange(200)}", f"{r.randrange(20_000)}.dwg"))
                except OSError:
                    pass
                if i % 50 == 0:
                    a = r.randrange(200)
                    try:
                        os.rename(self.p(f"{a}"), self.p(f"r{i}"))
                    except OSError:      # it is just being read
                        pass

        t = threading.Thread(target=work)
        t.start()
        time.sleep(0.2)
        self.go()
        try:
            until(lambda: self.files() is not None, 60)
            time.sleep(3)
        finally:
            stop.set()
            t.join()
        same(self.sova, self.d, 40)

    @only_windows
    def test_nightly_check(self):
        """A folder that becomes readable gives no notice. The nightly check has to find it."""
        for i in range(7):
            write(self.p("zaprta", f"{i}.dwg"))
        write(self.p("odprta", "a.dwg"))
        run("icacls", self.p("zaprta"), "/deny", "*S-1-1-0:(RD)")
        at = datetime.now() + timedelta(seconds=75)
        s = self.go(night=at.strftime("%H:%M"))
        until(lambda: self.files() is not None, 20)
        self.assertEqual(set(self.files()), {"odprta/a.dwg"})
        until(lambda: s.status()["folders"][0]["unread"] == 1, 5)
        run("icacls", self.p("zaprta"), "/remove:d", "*S-1-1-0")
        until(lambda: s.status()["folders"][0]["night"], 150, "nightly check")
        same(self.sova, self.d, 10)
        self.assertEqual(s.status()["folders"][0]["nightDifferences"], 7)
        self.assertEqual(s.status()["folders"][0]["unread"], 0)
        self.assertIn("nočni pregled je končan. Razlik, ki jih Windows ni sporočil: 7", s.log())
        self.assertEqual(self.sova.took["start"], 1, "only the differences")


class Many(Base):
    """5. and 6."""

    def make(self, n, at=0):
        def part(k):
            for i in range(k, n, 8):
                write(self.p(f"{at + i // 500}", "RISBE", f"{i}.{'dwg' if i % 2 else 'pdf'}"))
        l = [threading.Thread(target=part, args=(k,)) for k in range(8)]
        [t.start() for t in l]
        [t.join() for t in l]

    def test_renamed_at_once(self):
        """Folders are made and renamed, moved and swapped at once, as programs do with temporary names. What happens in them later must be seen."""
        write(self.p("a.dwg"))
        self.ready()
        for i in range(150):
            os.makedirs(self.p(f"nova{i}", "x"))
            os.rename(self.p(f"nova{i}"), self.p(f"prava{i}"))
            if i % 3 == 0:
                os.rename(self.p(f"prava{i}", "x"), self.p(f"prava{i}", "y"))
            if i % 5 == 4:                                              # two folders change places
                a, b = self.p(f"prava{i}"), self.p(f"prava{i - 1}")
                os.rename(a, a + ".t"), os.rename(b, a), os.rename(a + ".t", b)
        same(self.sova, self.d, 30)
        for i in range(150):
            for n in ("x", "y"):
                if os.path.isdir(self.p(f"prava{i}", n)):
                    write(self.p(f"prava{i}", n, f"pozneje{i}.dwg"))
        same(self.sova, self.d, 30)
        os.rename(self.p("prava7"), self.p("prava8", "notri"))
        same(self.sova, self.d, 30)
        write(self.p("prava8", "notri", "x", "se pozneje.dwg"))
        same(self.sova, self.d, 30)

    def test_50000_quickly(self):
        write(self.p("a.dwg"))
        s = self.ready()
        t = time.time()
        self.make(50_000)
        print(f"    50,000 files made in {time.time() - t:.0f} s")
        print(f"    right after {same(self.sova, self.d, 180):.0f} s more; notices were lost: {'preveč sprememb' in s.log()}")

    @unittest.skipIf(os.name != "nt", "test_linux.py does this for Linux, where the limit is another one")
    def test_lost_notices(self):
        self.make(3000)
        s = self.ready()
        suspend(s.p, True)                                             # the program does not listen, so Windows' buffer runs over
        try:
            self.make(20_000, at=100)
            os.rename(self.p("1"), self.p("ena"))
            remove(self.p("2"))
        finally:
            suspend(s.p, False)
        same(self.sova, self.d, 120)
        self.assertIn("preveč sprememb naenkrat", s.log(), "the buffer did not run over, so the test shows nothing")

    def test_random_work(self):
        r = random.Random(SEED)
        print(f"    SOKOL_SEED={SEED} SOKOL_MINUTES={MINUTES}")
        words = ["RISBE", "risbe", "Plošča", "Čep", "žleb", "PDF", "N26-0001", "sklop 1", "a b", "stari", "~tmp", ".skrito"]
        ends = [".dwg", ".dwg", ".dxf", ".pdf", ".PDF", ".tif", ".step", ".bak", ".tmp", ".txt", ".DWG"]

        def folders():
            return [x[0] for x in os.walk(self.d)]

        def name():
            return r.choice(words) + r.choice(["", "", " 2", "-3", str(r.randrange(30))])

        def step():
            d = r.choice(folders())
            here = [e for e in os.scandir(d)]
            f = [e.path for e in here if not e.is_dir()]
            k = [e.path for e in here if e.is_dir()]
            what = r.random()
            if what < 0.35:
                write(os.path.join(d, name() + r.choice(ends)), "x" * r.randrange(100))
            elif what < 0.45 and d.count(os.sep) - self.d.count(os.sep) < 7:
                os.mkdir(os.path.join(d, name()))
            elif what < 0.60 and f:
                os.replace(r.choice(f), os.path.join(r.choice(folders()), name() + r.choice(ends)))
            elif what < 0.72 and f:
                os.remove(r.choice(f))
            elif what < 0.80 and f:
                write(r.choice(f), "y" * r.randrange(100))
            elif what < 0.90 and k:
                os.rename(r.choice(k), os.path.join(r.choice(folders()), name()))
            elif what < 0.915 and k:
                remove(r.choice(k))
            elif what < 0.93:
                new = os.path.join(d, name())
                for i in range(30):
                    write(os.path.join(new, r.choice(["RISBE", "x"]), f"{i}{r.choice(ends)}"))
            elif what < 0.94:
                for i in range(200):
                    write(os.path.join(d, f"veliko{i}.dwg"))
            elif what < 0.97 and k:                                    # there and back
                a, b = r.choice(k), os.path.join(d, name())
                os.rename(a, b)
                os.rename(b, a)

        write(self.p("stalna.dwg"))
        self.ready()
        end, steps, checks = time.time() + MINUTES * 60, 0, 0
        while time.time() < end:
            for _ in range(r.randrange(20, 400)):
                try:
                    step()
                    steps += 1
                except OSError:                                        # it exists already, into itself, just being read
                    pass
                if r.random() < 0.02:
                    time.sleep(r.random() * 3)
                if time.time() > end:
                    break
            write(self.p("stalna.dwg"))                                # an empty folder would mean "the disk is away"
            same(self.sova, self.d, 40)
            checks += 1
        print(f"    {steps} steps, {checks} times the same, {len(self.files())} files at the end, whole lists sent: {self.sova.took['start']}")


class Away(Base):
    """8. and 9."""

    def test_sova_is_away_at_the_start(self):
        write(self.p("a.dwg"))
        self.sova.off()
        s = self.go(quick=10)
        until(lambda: "SOVA ne odgovarja na http://127.0.0.1" in s.status()["folders"][0]["sovaTrouble"]["now"], 20)
        self.assertIsNone(s.p.poll())
        self.sova.on()
        same(self.sova, self.d, 20)
        until(lambda: s.status()["folders"][0]["sovaTrouble"]["now"] == "", 10)

    def test_sova_goes_and_comes(self):
        write(self.p("a.dwg"))
        self.ready(quick=10)
        self.sova.off()
        for i in range(300):
            write(self.p(f"{i}.dwg"))
        time.sleep(2)
        os.remove(self.p("a.dwg"))
        self.sova.on()
        same(self.sova, self.d, 60)
        self.assertEqual(self.sova.took["start"], 1, "changes are kept while SOVA is away")

    def test_sova_was_restarted_and_knows_nothing(self):
        write(self.p("a.dwg"))
        self.ready(quick=10)
        self.sova.live.clear()
        same(self.sova, self.d, 30)                                    # the sign of life gets 409

    def test_lost_answers(self):
        """A request that was taken but whose answer was lost is not applied twice."""
        for i in range(200):
            write(self.p(f"{i}.dwg"))
        lost, done = set(), []

        def trouble(m):
            k = (m["run"], m["n"], m["kind"])
            if m["kind"] != "hello" and k not in lost:
                lost.add(k)
                return "lost"
            done.append(k)

        self.sova.trouble = trouble
        self.ready(quick=20)
        for i in range(5):
            os.rename(self.p(f"{i}.dwg"), self.p(f"r{i}.dwg"))
            os.remove(self.p(f"{100 + i}.dwg"))
            same(self.sova, self.d, 20)
        self.assertGreater(self.sova.repeated, 5)
        self.assertEqual(self.sova.took["start"], 2, "the same start twice, and no other")

    def test_errors_and_slow(self):
        for i in range(50):
            write(self.p(f"{i}.dwg"))
        r = random.Random(SEED)
        self.sova.trouble = lambda m: r.choice([None, None, 500, 503, 429, 409, "lost", ("slow", 0.5)])
        s = self.go(quick=50)
        until(lambda: self.files() is not None, 60)
        for i in range(30):
            write(self.p(f"n{i}.dwg"))
            time.sleep(0.1)
        self.sova.trouble = None
        same(self.sova, self.d, 60)
        self.assertIsNone(s.p.poll())

    def test_never_a_storm(self):
        write(self.p("a.dwg"))
        self.sova.trouble = lambda m: 409
        self.go(quick=10)
        time.sleep(10)                                                 # like 100 seconds: 0, 5, 10, 20, 40
        self.assertLess(len(self.sova.requests), 10)
        self.assertGreater(len(self.sova.requests), 3)

    def test_wrong_key(self):
        write(self.p("a.dwg"))
        s = self.go(quick=60, key="sova_napacen")                      # 5 minutes are now 5 seconds
        until(lambda: "ne sprejme ključa" in s.status()["folders"][0]["sovaTrouble"]["now"], 20)
        time.sleep(11)
        self.assertIn(len(self.sova.requests), (2, 3, 4))
        self.assertNotIn("sova_napacen", s.log() + repr(s.status()))
        self.sova.key = "sova_napacen"                                 # now it is right
        same(self.sova, self.d, 10)
        self.sova.key = KEY

    def test_refused_request(self):
        write(self.p("a.dwg"))
        s = self.ready(quick=60)                                       # an hour is now a minute
        self.sova.trouble = lambda m: 400 if m["kind"] in ("changes", "part") else None
        n = len(self.sova.requests)
        write(self.p("b.dwg"))
        until(lambda: "je zavrnila sporočilo" in s.status()["folders"][0]["sovaTrouble"]["now"], 10)
        time.sleep(15)
        l = [x for x in self.sova.requests[n:] if x[2] != "hello"]
        self.assertEqual([x[1:] for x in l], [("400", "changes"), ("200", "start"), ("400", "part")], "the whole list once, then an hour of silence")
        self.sova.trouble = None
        same(self.sova, self.d, 70)

    def test_something_else_answers(self):
        """A page that says 200 to everything is not SOVA."""
        write(self.p("a.dwg"))
        self.sova.trouble = lambda m: 200
        s = self.go(quick=10)
        until(lambda: "ni SOVA" in s.status()["folders"][0]["sovaTrouble"]["now"], 20)

    @only_windows
    def test_https(self):
        """A certificate that Windows does not trust is refused; the key is not sent. When Windows trusts it, everything goes on by itself."""
        cert, private = os.path.join(self.top, "c.pem"), os.path.join(self.top, "k.pem")
        run("openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "2", "-subj", "/CN=sokol-test", "-addext", "subjectAltName=IP:127.0.0.1", "-keyout", private, "-out", cert)
        self.sova.off()
        self.sova = Sova(KEY, certificate=(cert, private))
        write(self.p("a.dwg"))
        s = self.go(quick=10)
        until(lambda: "ni zaupanja vredno" in s.status()["folders"][0]["sovaTrouble"]["now"], 20)
        self.assertEqual(self.sova.requests, [])
        run("certutil", "-f", "-addstore", "Root", cert)
        try:
            same(self.sova, self.d, 60)
        finally:
            run("certutil", "-delstore", "Root", "sokol-test")

    def test_more_changes_than_fit(self):
        """More than 100,000 changes while SOVA is away: they are dropped and the whole list is sent."""
        write(self.p("a.dwg"))
        s = self.ready(quick=10)
        self.sova.off()
        for i in range(2000):
            write(self.p("m", f"{i}.dwg"))
        until(lambda: s.status()["folders"][0]["files"] == 2001, 30)
        for k in range(70):
            os.rename(self.p("m" if k == 0 else f"m{k - 1}"), self.p(f"m{k}"))
            time.sleep(1)
        self.sova.on()
        same(self.sova, self.d, 90)
        self.assertGreater(self.sova.took["start"], 1)

    def nothing_deleted(self, s, seconds=8):
        t, n = time.time(), len(self.files())
        time.sleep(seconds)
        self.assertEqual(self.removed(t - 1), [], "reported as deleted")
        self.assertEqual(len(self.files()), n)
        self.assertTrue(s.status()["folders"][0]["folderTrouble"]["now"], "status says nothing")

    def test_folder_goes_away_and_comes_back(self):
        for i in range(100):
            write(self.p(f"{i % 7}", f"{i}.dwg"))
        s = self.ready()
        other = os.path.join(self.top, "stran")
        os.rename(self.d, other)
        self.nothing_deleted(s)
        os.mkdir(self.d)                                               # an empty folder with the same name
        self.nothing_deleted(s, 12)
        os.rmdir(self.d)
        write(os.path.join(other, "1", "medtem.dwg"))
        os.remove(os.path.join(other, "0", "0.dwg"))
        os.rename(other, self.d)
        same(self.sova, self.d, 75)
        write(self.p("1", "potem.dwg"))
        same(self.sova, self.d, 6)

    def test_all_deleted_at_once(self):
        for i in range(500):
            write(self.p(f"{i % 5}", f"{i}.dwg"))
        s = self.ready()
        for i in range(5):
            remove(self.p(f"{i}"))
        self.nothing_deleted(s)

    def test_folder_is_not_there_at_the_start(self):
        os.rmdir(self.d)
        s = self.go()
        until(lambda: "ni." in s.status()["folders"][0]["folderTrouble"]["now"], 10)
        self.assertEqual(self.sova.requests, [])
        write(self.p("a.dwg"))
        same(self.sova, self.d, 25)

    @only_windows
    def test_disk_goes_away(self):
        """A real disk (a file that Windows shows as one) is taken away and comes back."""
        vhd, letter = os.path.join(self.top, "disk.vhdx"), "S:"

        def part(*l):
            f = os.path.join(self.top, "diskpart.txt")
            with open(f, "w") as x:
                x.write("\n".join(l))
            return run("diskpart", "/s", f)

        part(f'create vdisk file="{vhd}" maximum=200 type=expandable', f'select vdisk file="{vhd}"', "attach vdisk", "create partition primary", "format fs=ntfs quick", f"assign letter={letter[0]}")
        try:
            for i in range(50):
                write(f"{letter}\\Narocila\\{i}.dwg")
            s = self.go(roots={"narocila": f"{letter}\\Narocila"})
            same(self.sova, f"{letter}\\Narocila", 20)
            part(f'select vdisk file="{vhd}"', "detach vdisk")
            self.assertFalse(os.path.exists(f"{letter}\\"))
            self.nothing_deleted(s, 10)
            part(f'select vdisk file="{vhd}"', "attach vdisk")
            until(lambda: os.path.exists(f"{letter}\\Narocila"), 20)
            write(f"{letter}\\Narocila\\nova.dwg")
            same(self.sova, f"{letter}\\Narocila", 75)
        finally:
            run("diskpart", "/s", self.write_detach(vhd), ok=False)

    def write_detach(self, vhd):
        f = os.path.join(self.top, "detach.txt")
        with open(f, "w") as x:
            x.write(f'select vdisk file="{vhd}"\ndetach vdisk noerr')
        return f


class Names(Base):
    """10."""

    def test_names(self):
        long = os.path.join(*["zelo dolgo ime mape s šumniki čšž " + str(i) * 10 for i in range(9)])
        decomposed = "C\u030cep.dwg"                                   # Č as two characters: stays like this
        names = ["Plošča čšž ĆĐ.dwg", "  presledki  na začetku.dwg", "日本 – “x”.dwg", "emoji 🐦.dwg", "a'b&c%20#.dwg", decomposed, os.path.join(long, "globoko.dwg")]
        self.assertGreater(len(self.p(long)), 300)
        for n in names:
            write(self.p(n))
        self.ready()
        want = {n.replace(os.sep, "/") for n in names}
        self.assertEqual(set(self.files()), want)
        for i, n in enumerate(names):                                  # and as changes
            write(self.p(n), "changed" + "x" * i)
        write(self.p(long, "RISBE", "še globlje.pdf"))
        same(self.sova, self.d, 8)
        self.assertEqual(set(self.files()), want | {long.replace(os.sep, "/") + "/RISBE/še globlje.pdf"})
        os.rename(raw(self.p(long.split(os.sep)[0])), raw(self.p("Žaga")))
        same(self.sova, self.d, 8)
        self.assertEqual(sum(k.startswith("Žaga/") for k in self.files()), 2)

    @only_windows
    def test_name_that_is_no_text(self):
        write(self.p("ok.dwg"))
        write(self.p("pol \ud800 znaka.dwg"))
        self.go()
        until(lambda: self.files() is not None, 20)
        self.assertEqual(list(self.files()), ["ok.dwg"])

    @only_windows
    def test_short_names(self):
        run("fsutil", "8dot3name", "set", self.d[:2], "0", ok=False)
        write(self.p("Naročila za stroj", "Dolgo ime risbe.dwg"))
        write(self.p("Naročila za stroj", "Druga dolga risba.dwg"))
        k = ctypes.windll.kernel32

        def short(p):
            b = ctypes.create_unicode_buffer(1000)
            k.GetShortPathNameW(p, b, 1000)
            return b.value

        d = short(self.p("Naročila za stroj"))
        f = os.path.basename(short(self.p("Naročila za stroj", "Dolgo ime risbe.dwg")))
        if "~" not in os.path.basename(d) or "~" not in f:
            self.skipTest("this disk makes no short names")
        self.ready()
        d = os.path.join(self.d, os.path.basename(d))
        write(os.path.join(d, f), "through the short name")
        same(self.sova, self.d, 8)
        write(os.path.join(d, "nova risba z dolgim imenom.dwg"))
        same(self.sova, self.d, 8)
        os.remove(os.path.join(d, os.path.basename(short(self.p("Naročila za stroj", "Druga dolga risba.dwg")))))
        same(self.sova, self.d, 8)
        os.rename(os.path.join(d, f), os.path.join(d, "Preimenovana risba.dwg"))
        same(self.sova, self.d, 8)
        os.rename(d, self.p("Kratko"))
        same(self.sova, self.d, 8)
        self.assertFalse([p for p in self.files() if "~" in p])

    @only_windows
    def test_folder_it_may_not_read(self):
        write(self.p("a", "1.dwg"))
        write(self.p("zaprta", "2.dwg"))
        run("icacls", self.p("zaprta"), "/deny", "*S-1-1-0:(RD)")
        try:
            s = self.go()
            until(lambda: self.files() is not None, 20)
            self.assertEqual(set(self.files()), {"a/1.dwg"})
            until(lambda: s.status()["folders"][0]["unread"] == 1, 5)
        finally:
            run("icacls", self.p("zaprta"), "/remove:d", "*S-1-1-0")


if __name__ == "__main__":
    print(f"SOKOL_SEED={SEED}")
    unittest.main(verbosity=2)
