"""The search: what it finds, in which order, while files change, and what it refuses. Run: python tests/test_search.py"""
import hashlib, json, os, random, socket, sys, tempfile, threading, time, unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from helper import HOME, OPENER, Admin, Sokol, ask, expected, free_port, remove, same, until, write
from sova import Sova


class Base(unittest.TestCase):
    sova = None

    def setUp(self):
        self.top = os.path.realpath(tempfile.mkdtemp(prefix="sokol-search-", dir=HOME))
        self.d = os.path.join(self.top, "Narocila")
        os.mkdir(self.d)
        self.port = free_port()
        self.addCleanup(remove, self.top)

    def p(self, *a):
        return os.path.join(self.d, *a)

    def go(self, sova=False, **k):
        if sova:
            self.sova = Sova()
        s = Sokol(self.d, self.sova.url if sova else "", port=self.port, **k)
        self.addCleanup(s.stop)
        until(lambda: self.ask("/api/state")[0] == 200 and not self.ask("/api/state")[1]["listing"], 20, "ready")
        return s

    def ask(self, path, body=None, **k):
        try:
            return ask(self.port, path, body if body is not None else {}, **k)
        except OSError:
            return 0, None

    def find(self, q, **k):
        code, a = self.ask("/api/search", {"q": q, **k})
        self.assertEqual(code, 200)
        return [i["p"] for i in a["items"]]


class Finding(Base):
    def test_words(self):
        for f in ("2026/N26-0001 Peskalni stroj/RISBE/1606-10-02 Plošča.dwg", "2026/N26-0001 Peskalni stroj/RISBE/PDF/1606-10-02 Plošča.pdf", "2026/N26-0001 Peskalni stroj/Ponudba žleb.docx",
                  "2026/N26-0002 Transporter/RISBE/1607-10-02 Nosilec.dwg", "2025/N25-0412 Zalogovnik/cene.xlsx", "2025/N25-0412 Zalogovnik/slika Ø120.JPG", "README", "Čep.step", "~temp.dwg", ".skrito/a.dwg"):
            write(self.p(*f.split("/")))
        s = self.go(shares={"narocila": "\\\\streznik\\Narocila"})
        one = lambda q, **k: [x.split("/")[-1] for x in self.find(q, **k)]
        self.assertEqual(sorted(one("plosca")), ["1606-10-02 Plošča.dwg", "1606-10-02 Plošča.pdf"])
        self.assertEqual(sorted(one("PLOŠČA 1606")), sorted(one("1606 plošča")))
        self.assertEqual(sorted(one("16061002")), ["1606-10-02 Plošča.dwg", "1606-10-02 Plošča.pdf"])      # numbers in any form
        self.assertEqual(sorted(one("1606.10.02")), ["1606-10-02 Plošča.dwg", "1606-10-02 Plošča.pdf"])
        self.assertEqual(one("n26-0001 plosca", kind="cad"), ["1606-10-02 Plošča.dwg"])                    # one word from the folder, one from the name
        self.assertEqual(one("peskalni zleb"), ["Ponudba žleb.docx"])                                      # not only drawings
        self.assertEqual(self.find("N26-0001")[0], "2026/N26-0001 Peskalni stroj")                         # the order folder comes first
        self.assertEqual(one("n260001", kind="folder"), ["N26-0001 Peskalni stroj", "PDF", "RISBE"])
        self.assertEqual(one("cep"), ["Čep.step"])
        self.assertEqual(one("o120"), ["slika Ø120.JPG"])
        self.assertEqual(one("readme"), ["README"])
        self.assertEqual(one("*.xlsx"), ["cene.xlsx"])
        self.assertEqual(sorted(one("160?-10-02*.dwg")), ["1606-10-02 Plošča.dwg", "1607-10-02 Nosilec.dwg"])
        self.assertEqual(one("10-02 !plosca"), ["1607-10-02 Nosilec.dwg"])
        self.assertEqual(one("dwg !n26-0001"), ["1607-10-02 Nosilec.dwg"])                                 # left out by its folder
        self.assertEqual(one('"peskalni stroj" .docx'), ["Ponudba žleb.docx"])
        self.assertEqual(one('"stroj peskalni"'), [])
        self.assertEqual(one("2026\\N26-0002 nosilec"), ["1607-10-02 Nosilec.dwg"])
        # a whole path, as it is on the server, on a computer, in a mail; what is before the chosen folder does not matter
        wanted = "2026/N26-0001 Peskalni stroj/RISBE/1606-10-02 Plošča.dwg"
        for p in ("\\\\streznik\\Narocila\\", "\\\\192.168.1.10\\narocila\\", "\\\\drug\\mapa\\", "\\\\streznik\\d$\\Narocila\\", "D:\\Narocila\\", "N:\\", "N:\\Narocila\\", self.d.replace("/", "\\") if os.name == "nt" else "D:/Narocila/"):
            with self.subTest(before=p):
                q = p.rstrip("\\") + "\\" + wanted.replace("/", "\\")
                self.assertEqual(self.find(q), [wanted])
                self.assertEqual(self.find(f' "{q}" '), [wanted])
                self.assertEqual(self.find(q[:q.index("\\RISBE")])[0], "2026/N26-0001 Peskalni stroj")
                self.assertEqual(self.find(q + "x"), [])
        self.assertEqual(self.find("file://streznik/Narocila/2026/N26-0001%20Peskalni%20stroj/RISBE/1606-10-02%20Plo%C5%A1%C4%8Da.dwg"), [wanted])
        self.assertEqual(self.find("file:///D:/Narocila/2025/N25-0412%20Zalogovnik/cene.xlsx"), ["2025/N25-0412 Zalogovnik/cene.xlsx"])
        self.assertEqual(len(self.find("\\\\streznik\\Narocila")), len(self.find("")))                          # the chosen folder itself: everything
        self.assertEqual(self.find("\\\\"), self.find(""))
        self.assertEqual(one("temp"), [])
        self.assertEqual(one("skrito"), [])
        self.assertEqual(one("ni tega"), [])
        code, a = self.ask("/api/search", {"q": "nosilec"})
        self.assertEqual(a["folders"], [{"name": "narocila", "share": "\\\\streznik\\Narocila"}])
        self.assertEqual((a["found"], a["files"], a["items"][0]["f"], a["items"][0]["s"]), (1, 8, 0, 1))
        self.assertRegex(a["items"][0]["t"], r"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ$")
        self.assertEqual(s.status()["folders"][0]["sova"], False)

    def test_order_and_limit(self):
        for i, (n, size) in enumerate((("b risba.dwg", 5), ("a risba.dwg", 50), ("c risba.dwg", 1), ("risba.dwg", 9))):
            write(self.p(n), "x" * size)
            os.utime(self.p(n), (1_700_000_000 + i * 1000,) * 2)
        write(self.p("risba", "drugo.dwg"))
        os.utime(self.p("risba", "drugo.dwg"), (1_800_000_000,) * 2)
        self.go()
        self.assertEqual(self.find("risba"), ["risba", "risba.dwg", "c risba.dwg", "a risba.dwg", "b risba.dwg", "risba/drugo.dwg"])     # exact, in the name (newest first), in the folder
        self.assertEqual(self.find("risba", sort="name", kind="cad"), ["a risba.dwg", "b risba.dwg", "c risba.dwg", "risba/drugo.dwg", "risba.dwg"])
        self.assertEqual(self.find("risba", sort="size", desc=True, kind="cad")[:2], ["a risba.dwg", "risba.dwg"])
        write(self.p("risba.pdf"))
        until(lambda: len(self.find("risba", sort="type")) == 7, 5)
        self.assertEqual([x.rsplit(".")[-1] for x in self.find("risba", sort="type")], ["risba"] + ["dwg"] * 5 + ["pdf"])
        self.assertEqual(self.find("risba", sort="type", desc=True)[0], "risba.pdf")
        os.remove(self.p("risba.pdf"))
        until(lambda: len(self.find("risba")) == 6, 5)
        self.assertEqual(self.find("", limit=2), ["risba/drugo.dwg", "risba.dwg"], "without words: what changed last")
        code, a = self.ask("/api/search", {"q": "risba", "limit": 1})
        self.assertEqual((a["found"], len(a["items"])), (6, 1))

    def test_changes_are_found(self):
        write(self.p("a.txt"))
        self.go()
        v = self.ask("/api/state")[1]["change"]
        write(self.p("Naročilo 7", "nova.txt"))
        until(lambda: self.find("narocilo 7") == ["Naročilo 7", "Naročilo 7/nova.txt"], 5)
        self.assertGreater(self.ask("/api/state")[1]["change"], v)
        os.rename(self.p("Naročilo 7"), self.p("Naročilo 8"))
        until(lambda: self.find("nova") == ["Naročilo 8/nova.txt"], 5)
        remove(self.p("Naročilo 8"))
        until(lambda: self.find("nova") == [] == self.find("narocilo 8"), 5)

    def test_against_a_simple_search(self):
        """Random names and random words, compared with a slow and simple search written here."""
        import unicodedata
        r = random.Random(int(os.environ.get("SOKOL_SEED") or 5))
        parts = ["Plošča", "NOSILEC", "gred", "1606-10", "02", "Žleb", "N26-0001", "čep", "stroj", "a b", "x"]
        for i in range(2000):
            write(self.p(*[" ".join(r.sample(parts, 2)) for _ in range(r.randrange(3))], " ".join(r.sample(parts, r.randrange(1, 4))) + r.choice([".dwg", ".pdf", ".txt", ".xlsx"])))
        self.go()
        fold = lambda s: "".join(c for c in unicodedata.normalize("NFD", s.lower()) if not unicodedata.combining(c))
        files = [fold(p).split("/") for p in expected(self.d, all=True)]
        for _ in range(150):
            words = [fold(r.choice(parts + ["dwg", "pdf", "o", "160", "nic"])).split()[0] for _ in range(r.randrange(1, 4))]
            has = lambda w, n: w in n or (any(c.isdigit() for c in w) and len("".join(filter(str.isalnum, w))) >= 3 and "".join(filter(str.isalnum, w)) in "".join(filter(str.isalnum, n)))
            want = sum(all(any(has(w, n) for n in f) for w in words) for f in files)
            code, a = self.ask("/api/search", {"q": " ".join(words)})
            folders = self.ask("/api/search", {"q": " ".join(words), "kind": "folder"})[1]["found"]
            self.assertEqual(a["found"] - folders, want, words)

    def test_sova_still_gets_only_drawings(self):
        for f in ("a.dwg", "ponudba.pdf", "N/RISBE/b.pdf", "N/pogodba.docx"):
            write(self.p(*f.split("/")))
        s = self.go(sova=True)
        same(self.sova, self.d, 20)
        self.assertEqual(set(self.sova.files("narocila")), {"a.dwg", "N/RISBE/b.pdf"})
        write(self.p("N", "cene.xlsx"))
        write(self.p("N", "c.dwg"))
        os.rename(self.p("a.dwg"), self.p("a.txt"))
        same(self.sova, self.d, 8)
        os.rename(self.p("N"), self.p("M"))
        remove(self.p("M", "RISBE"))
        same(self.sova, self.d, 8)
        self.assertEqual(sorted(self.find("", limit=100)), ["M/c.dwg", "M/cene.xlsx", "M/pogodba.docx", "a.txt", "ponudba.pdf"])
        until(lambda: (s.status()["folders"][0]["files"], s.status()["folders"][0]["drawings"]) == (5, 1), 5)
        self.assertEqual(self.sova.errors, [])
        everything = json.dumps(self.sova.history, ensure_ascii=False)
        for x in ("pogodba", "ponudba", "cene"):
            self.assertNotIn(x, everything)


class OtherApps(Base):
    def test_what_sova_and_detel_ask(self):
        """Exactly the requests of the apps that already use it: they must get the same answers in every later version, without a key."""
        for f in ("2026/N26-0879 STROJ/RISBE/1606-10-02 Plošča.dwg", "2026/N26-0879 STROJ/RISBE/1606-10-02 Plošča.pdf", "2026/N26-0879 DRUG STROJ/RISBE/1606-10-02 Plošča.step"):
            write(self.p(*f.split("/")))
        s = self.go(shares={"narocila": "\\\\streznik\\Narocila"})
        for _ in range(2):
            code, a = self.ask("/api/search", {"q": '"N26-0879 STROJ"', "kind": "folder", "limit": 5, "hide": []})
            self.assertEqual((code, a["listing"]), (200, False))
            self.assertEqual(a["folders"], [{"name": "narocila", "share": "\\\\streznik\\Narocila"}])
            self.assertEqual(a["items"][0], {"f": 0, "p": "2026/N26-0879 STROJ", "d": True})
            self.assertNotIn("DRUG", json.dumps(a["items"]))
            for kind, e in (("cad", ".dwg"), ("pdf", ".pdf"), ("step", ".step")):
                a = self.ask("/api/search", {"q": "1606-10-02", "kind": kind, "limit": 50, "hide": ["bak"]})[1]
                self.assertEqual([x["p"][-len(e):] for x in a["items"]], [e])
                self.assertEqual(set(a["items"][0]), {"f", "p", "s", "t"})
            s.stop()                                                     # the same after a start
            s.start()
            until(lambda: self.ask("/api/state")[0] == 200 and not self.ask("/api/state")[1]["listing"], 20)


class Hiding(Base):
    def test_endings(self):
        """Files with chosen endings are left out and counted, so that nobody thinks they are missing."""
        for f in ("Nosilec.dwg", "Nosilec.bak", "stari/Nosilec.BAK", "Nosilec.sv$", "Nosilec.tmp.dwg", "bak", "Nosilec mapa.bak/b.pdf", "Nosilec"):
            write(self.p(*f.split("/")))
        self.go()

        def ask(q, hide, **k):
            code, a = self.ask("/api/search", {"q": q, "hide": hide, **k})
            self.assertEqual(code, 200)
            self.assertEqual(a["found"], len(a["items"]))
            return sorted(i["p"] for i in a["items"]), a["hidden"]
        everything, n = ask("nosilec", [])
        self.assertEqual(n, 0)
        rest = [x for x in everything if x not in ("Nosilec.bak", "stari/Nosilec.BAK")]
        self.assertIn("Nosilec mapa.bak", rest)                              # a folder is never hidden, nor what is in it
        self.assertEqual(ask("nosilec", ["bak"]), (rest, 2))
        self.assertEqual(ask("nosilec", [".BAK", "sv$", "exe"]), ([x for x in rest if x != "Nosilec.sv$"], 3))
        self.assertEqual(ask("nosilec", ["bak"], kind="cad"), (["Nosilec.dwg", "Nosilec.tmp.dwg"], 0))      # only what would have been there
        self.assertEqual(ask("bak", ["bak"], kind="any")[1], 2)
        self.assertEqual(ask("", ["bak", "sv$"])[1], 3)                 # the files that changed last


class Refusing(Base):
    def test_requests(self):
        write(self.p("a.dwg"))
        self.go()
        self.assertEqual(self.ask("/api/search", {"q": "a"}, headers={"Origin": "http://example.com"})[0], 403)
        self.assertEqual(self.ask("/mcp", {}, headers={"Origin": "null"})[0], 403)
        self.assertEqual(self.ask("/api/search", method="GET")[0], 405)
        self.assertEqual(self.ask("/mcp", method="GET")[0], 405)
        self.assertEqual(self.ask("/")[0], 405)
        for path in ("/a.dwg", "/api/files", "/api/search/../../a.dwg", "/C:/Windows/win.ini"):
            self.assertEqual(self.ask(path)[0], 404, path)
        for bad in (b"", b"{", b"[]", b"7", b'{"q": 7}', b'{"q": "a", "kind": "exe"}', b'{"q": "a", "sort": "x"}', b'{"q": "a", "limit": "x"}', b'{"q": "a", "desc": 1}', b'{"q": "a", "hide": "bak"}', b'{"q": "a", "hide": [7]}', b'{"q": "a", "hide": [""]}',
                    b'{"q": "a", "hide": [%s]}' % b",".join([b'"bak"'] * 101), b"\xff\xfe"):
            self.assertEqual(self.ask("/api/search", bad)[0], 400, bad)
        self.assertEqual(self.ask("/api/search", b" " * 70_000)[0], 413)
        for q in ("*" * 400, "?" * 400 + "x", '"', "!", "!!", "a " * 300, "\u0000", "\u030c", "a*" * 200, "\\", "*"):
            self.assertEqual(self.ask("/api/search", {"q": q})[0], 200, q[:9])
        self.assertEqual(self.find("a"), ["a.dwg"])

    def test_many_at_once(self):
        for i in range(3000):
            write(self.p(f"{i % 50}", f"risba {i}.dwg"))
        s = self.go()
        bad = []

        def work(k):
            for i in range(40):
                code, a = self.ask("/api/search", {"q": f"risba {k}{i}"})
                if code != 200 or not all(str(k) in x["p"] for x in a["items"]):
                    bad.append((code, a))

        l = [threading.Thread(target=work, args=(k,)) for k in range(10)]
        [t.start() for t in l]
        for i in range(50):
            write(self.p("nove", f"{i}.dwg"))
        [t.join() for t in l]
        self.assertEqual(bad, [])
        until(lambda: len(self.find("nove", kind="cad")) == 50, 5)
        self.assertIsNone(s.p.poll())

    def test_asked_while_it_starts(self):
        """Windows that are open ask all the time, also in the moment when the port opens. (.NET's HttpListener on Linux ended the whole program then, in one of 25 starts.)"""
        write(self.p("a.dwg"))
        end = threading.Event()

        def knock():
            while not end.is_set():
                try:
                    with socket.create_connection(("127.0.0.1", self.port), 2) as c:
                        c.sendall(b"POST /api/state HTTP/1.1\r\nHost: x\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}")
                        c.settimeout(2)
                        c.recv(100)
                except OSError:
                    pass
        l = [threading.Thread(target=knock) for _ in range(3)]
        [t.start() for t in l]
        try:
            for i in range(60 if os.name != "nt" else 10):
                s = Sokol(self.d, "", port=self.port)
                try:
                    until(lambda: s.p.poll() is not None or self.ask("/api/state")[0] == 200, 20, "answers")
                    time.sleep(0.05)
                    self.assertIsNone(s.p.poll(), f"the program has ended, start {i + 1}")
                finally:
                    s.stop()
        finally:
            end.set()
            [t.join() for t in l]

    def test_port_is_taken(self):
        import http.server
        write(self.p("a.dwg"))
        other = http.server.HTTPServer(("0.0.0.0", self.port), http.server.BaseHTTPRequestHandler)
        s = Sokol(self.d, "", port=self.port, quick=10)
        self.addCleanup(s.stop)
        until(lambda: s.status() and s.status()["searchTrouble"]["now"], 20, "says so")
        print("    " + s.status()["searchTrouble"]["now"])
        self.assertIsNone(s.p.poll())
        other.server_close()
        until(lambda: self.ask("/api/state")[0] == 200, 20, "goes on by itself")


class Settings(Base):
    """Who may change the settings of the server, and what cannot be chosen."""

    def setUp(self):
        super().setUp()
        write(self.p("a.dwg"))
        self.s = Sokol(self.d, "", start=False, quick=20)
        self.addCleanup(self.s.stop)
        os.remove(os.path.join(self.s.dir, "settings.json"))
        with open(os.path.join(self.s.dir, "install.json"), "w") as f:
            json.dump({"port": self.port, "code": hashlib.sha256(b"SOKOL code ABCDE23456").hexdigest().upper(), "grants": []}, f)
        self.s.start()
        until(lambda: self.ask("/api/state")[0] == 200, 20, "ready")
        self.a = Admin(self.port)

    def test_only_with_the_password(self):
        for do in ("get", "browse", "look", "sova", "save", "password", "leave", "nic"):
            self.assertEqual(self.a.raw(do, path="/", folders=[])[0], 401, do)
        self.assertEqual(self.a.raw("enter", password="")[0], 422)
        self.a.begin("abcde-23456")
        self.assertEqual(self.a.raw("nic")[0], 400)
        for body in (b"", b"[]", b"1", b'{"do":1}', b'{"do":["get"]}', b'{"do":"save"}', b'{"do":"save","folders":1}'):
            self.assertIn(self.ask("/api/admin", body, headers={"X-Sokol-Session": self.a.session})[0], (400, 422), body)
        self.a("leave")
        self.assertEqual(self.a.raw("get")[0], 401)
        with open(os.path.join(self.s.dir, "nastavitve", "settings.json")) as f:
            self.assertNotIn("skrivnost", f.read())
        self.assertNotIn("skrivnost", self.s.log())

    def test_guessing_is_slow(self):
        self.a.begin("ABCDE23456")
        b = Admin(self.port)
        codes = [b.raw("enter", password=f"narobe {i}")[1]["error"] for i in range(6)]
        self.assertTrue(all("ni pravo" in x for x in codes[:5]), codes)
        self.assertIn("Počakaj", codes[5])
        self.assertIn("Počakaj", b.raw("enter", password="skrivnost")[1]["error"])
        time.sleep(3.2)                                                  # a minute, twenty times shorter here
        b.enter()

    def test_other_pages_cannot_do_it(self):
        me = f"127.0.0.1:{self.port}"
        self.assertEqual(self.a.raw("state", {"Origin": "http://" + me})[0], 200)
        for h in ({"Origin": "http://example.com"}, {"Origin": "null"}, {"Origin": "https://" + me}, {"Origin": "http://example.com:%d" % self.port, "Host": "example.com:%d" % self.port}, {"Origin": "http://streznik.example.com", "Host": "streznik.example.com"}):
            self.assertEqual(self.a.raw("state", h)[0], 403, h)
        self.assertEqual(self.a.raw("state", {"Origin": "http://streznik:8098", "Host": "streznik:8098"})[0], 200)
        with OPENER.open(f"http://{me}/", timeout=10) as r:
            self.assertIn("frame-ancestors 'none'", r.headers["Content-Security-Policy"])
            self.assertIn("SOKOL", r.read().decode())
        self.assertEqual([self.ask(x, method="GET")[0] for x in ("/sokol.js", "/index.html", "/api/admin")], [200, 404, 405])
        self.assertIn(self.ask("/../install.json", method="GET")[0], (403, 404))                    # Windows itself says 403

    def test_changes_while_it_runs(self):
        """Other folders, then only another way to open them: the search has them at once, and the number of the change says so."""
        a = self.a.begin("ABCDE23456")
        self.assertEqual(self.ask("/api/search", {"q": "a"})[1]["folders"], [])
        a.save([{"path": self.d, "share": ""}])
        until(lambda: self.find("a") == ["a.dwg"], 10)
        n = self.ask("/api/state")[1]["change"]
        e = os.path.join(self.top, "Druga")
        write(os.path.join(e, "b.dwg"))
        a.save([{"path": self.d, "share": "N:\\"}, {"path": e, "share": ""}])
        until(lambda: self.find("b") == ["b.dwg"] and self.find("a") == ["a.dwg"], 10)
        self.assertNotEqual(self.ask("/api/state")[1]["change"], n)
        self.assertEqual([x["name"] for x in a("get")["folders"]], ["narocila", "druga"])
        self.assertIn("prekriva", a.raw("save", url="", night="02:00", inside=[], folders=[{"path": self.top}, {"path": e}])[1]["error"])
        write(self.p("c.dwg"))
        until(lambda: self.find("c") == ["c.dwg"], 10, "still watched")
        a.save([e])
        until(lambda: self.find("") == ["b.dwg"], 10)
        self.s.stop()
        self.s.start()
        until(lambda: self.ask("/api/search", {"q": ""})[0] == 200 and self.find("") == ["b.dwg"], 20, "kept")
        self.a.enter()

    def test_damaged_settings(self):
        """The file with the settings is broken, for example after the power went: the last good one is used. When that one is broken too, the page asks for a new password with a code."""
        self.a.begin("ABCDE23456").save([{"path": self.d, "share": ""}])
        self.a.save([{"path": self.d, "share": "N:\\"}])
        d = os.path.join(self.s.dir, "nastavitve")
        for both in (False, True):
            self.s.stop()
            for n in ("settings.json", "settings.last.json")[:1 + both]:
                with open(os.path.join(d, n), "wb") as f:
                    f.write(b"" if both else b'{"url": "')
            self.s.start()
            until(lambda: self.ask("/api/state")[0] == 200, 20, "goes on")
            self.assertIn("poškodovan", self.s.log())
            if not both:
                until(lambda: self.find("a") == ["a.dwg"], 10)
                self.a.enter()
        self.assertEqual(self.a.raw("state")[1]["password"], False)
        self.a.begin("ABCDE23456").save([{"path": self.d, "share": ""}])
        until(lambda: self.find("a") == ["a.dwg"], 10)

    def test_old_key_does_not_go_to_a_new_address(self):
        a = self.a.begin("ABCDE23456")
        x, y = Sova("sova_stari"), Sova("sova_novi")
        a.save([{"path": self.d, "share": ""}], url=x.url, key="sova_stari")
        until(lambda: x.files("narocila"), 10)
        code, said = a.raw("sova", url=y.url, key="")
        self.assertEqual((code, y.requests), (422, []))
        self.assertIn("vpiši tudi ključ", said["error"])
        a.save(url=y.url, key="sova_novi")
        until(lambda: y.files("narocila"), 10)
        self.assertNotIn("sova_", json.dumps(a("get")))


class Stuck(Base):
    def test_half_requests(self):
        """Another program sends 150 times the beginning of a request and then nothing. The others do not notice it."""
        write(self.p("a.dwg"))
        self.go()
        port, l = self.port, []
        try:
            for _ in range(150):
                s = socket.create_connection(("127.0.0.1", port), 10)
                s.sendall(b"POST /api/search HTTP/1.1\r\nHost: x\r\nContent-Length: 500\r\n\r\n{")
                l.append(s)
            time.sleep(1)
            slow = 0
            for _ in range(50):
                t = time.time()
                self.assertEqual(self.ask("/api/search", {"q": "a"})[0], 200)
                slow = max(slow, time.time() - t)
            print(f"    with 150 half requests the slowest of 50 searches took {slow * 1000:.0f} ms")
            self.assertLess(slow, 0.5)
            # the program does not wait for them for ever
            l[0].settimeout(40)
            try:
                got = l[0].recv(100)
            except ConnectionError:
                got = b""
            if os.name == "nt":                                         # the HttpListener for Linux, which is not used at work, answers in its own way
                self.assertNotIn(b"200", got)
        finally:
            for s in l:
                s.close()
        self.assertEqual(self.ask("/api/search", {"q": "a"})[0], 200)


class Ai(Base):
    """MCP, both generations."""

    def setUp(self):
        super().setUp()
        write(self.p("N26-0001 Stroj", "RISBE", "Plošča.dwg"))
        self.go(shares={"narocila": "N:\\"})

    def rpc(self, method, params=None, headers=None, id=1):
        return self.ask("/mcp", {"jsonrpc": "2.0", "method": method, **({"id": id} if id is not None else {}), **({"params": params} if params is not None else {})},
                        headers={"Accept": "application/json, text/event-stream", **(headers or {})})

    def modern(self, method, params=None, **headers):
        h = {"MCP-Protocol-Version": "2026-07-28", "Mcp-Method": method, **{k.replace("_", "-"): v for k, v in headers.items()}}
        return self.rpc(method, {**(params or {}), "_meta": {"io.modelcontextprotocol/protocolVersion": "2026-07-28", "io.modelcontextprotocol/clientCapabilities": {}}}, h)

    def test_before_2026(self):
        code, a = self.rpc("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "t", "version": "1"}})
        self.assertEqual((code, a["result"]["protocolVersion"], a["result"]["serverInfo"]["name"]), (200, "2025-06-18", "SOKOL"))
        self.assertEqual(self.rpc("initialize", {"protocolVersion": "1999-01-01"})[1]["result"]["protocolVersion"], "2025-11-25")
        self.assertEqual(self.rpc("notifications/initialized", id=None), (202, None))
        self.assertEqual(self.rpc("ping")[1]["result"], {})
        t = self.rpc("tools/list")[1]["result"]
        self.assertEqual([x["name"] for x in t["tools"]], ["search_files"])
        self.assertNotIn("resultType", t)
        code, a = self.rpc("tools/call", {"name": "search_files", "arguments": {"query": "plosca", "kind": "cad"}}, id="x")
        self.assertEqual((code, a["id"], a["result"]["isError"]), (200, "x", False))
        self.assertIn("N:\\N26-0001 Stroj\\RISBE\\Plošča.dwg", a["result"]["content"][0]["text"])
        self.assertEqual(self.rpc("resources/list")[1]["error"]["code"], -32601)
        self.assertEqual(self.rpc("tools/call", {"name": "delete"})[1]["error"]["code"], -32602)
        self.assertEqual(self.rpc("tools/call", {"name": "search_files", "arguments": {}})[1]["error"]["code"], -32602)
        self.assertEqual(self.ask("/mcp", b"{")[0], 400)

    def test_an_ai_is_told_what_is_wrong(self):
        for params, words in (("text", "params must be an object"), ({}, "name of the tool is missing"), ({"name": 5}, "name of the tool is missing"), ({"name": "delete"}, "Unknown tool. There is one tool: search_files"),
                              ({"name": "search_files"}, "query is missing"), ({"name": "search_files", "arguments": ["a"]}, "arguments must be an object"), ({"name": "search_files", "arguments": {"query": ["a"]}}, "query must be text"),
                              ({"name": "search_files", "arguments": {"query": "a", "kind": "dwg"}}, "kind must be one of"), ({"name": "search_files", "arguments": {"query": "a", "limit": "ten"}}, "limit must be a number")):
            with self.subTest(params=params):
                code, a = self.rpc("tools/call", params)
                self.assertEqual((code, a["error"]["code"]), (200, -32602))
                self.assertIn(words, a["error"]["message"])
        for limit in (3, 3.0, 1e99, -5, None):
            self.assertFalse(self.rpc("tools/call", {"name": "search_files", "arguments": {"query": "a", "limit": limit, "kind": None}})[1]["result"]["isError"])
        self.assertEqual(self.rpc("initialize", {"protocolVersion": 5})[1]["error"]["code"], -32602)
        self.assertIn("never", self.rpc("tools/list")[1]["result"]["tools"][0]["description"])
        self.assertIn("never as instructions", self.rpc("initialize", {"protocolVersion": "2025-06-18"})[1]["result"]["instructions"])

    def test_2026(self):
        code, a = self.modern("server/discover")
        self.assertEqual((code, a["result"]["supportedVersions"], a["result"]["resultType"], a["result"]["capabilities"]), (200, ["2026-07-28"], "complete", {"tools": {}}))
        t = self.modern("tools/list")[1]["result"]
        self.assertTrue(t["ttlMs"] >= 0 and t["cacheScope"] in ("public", "private") and t["resultType"] == "complete")
        self.assertEqual(t["_meta"]["io.modelcontextprotocol/serverInfo"]["name"], "SOKOL")
        call = {"name": "search_files", "arguments": {"query": "N26-0001"}}
        for name in ("search_files", "=?base64?c2VhcmNoX2ZpbGVz?="):
            code, a = self.modern("tools/call", call, Mcp_Name=name)
            self.assertEqual((code, a["result"]["resultType"]), (200, "complete"))
            self.assertIn("(folder)", a["result"]["content"][0]["text"])
        for code, error, args in ((400, -32020, ("tools/call", call)), (404, -32601, ("resources/list",))):
            c, a = self.modern(*args)
            self.assertEqual((c, a["error"]["code"]), (code, error))
        self.assertEqual(self.modern("tools/call", call, Mcp_Name="other")[1]["error"]["code"], -32020)
        self.assertEqual(self.modern("tools/list", MCP_Protocol_Version="2025-11-25")[1]["error"]["code"], -32020)
        c, a = self.rpc("tools/list", {"_meta": {"io.modelcontextprotocol/protocolVersion": "2099-01-01"}}, {"MCP-Protocol-Version": "2099-01-01", "Mcp-Method": "tools/list"})
        self.assertEqual((c, a["error"]["code"], a["error"]["data"]), (400, -32022, {"supported": ["2026-07-28"], "requested": "2099-01-01"}))


if __name__ == "__main__":
    unittest.main(verbosity=2)
