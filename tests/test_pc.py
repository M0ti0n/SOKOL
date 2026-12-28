"""The window for the computers, on a real Windows: it is started, typed into, and a file is opened over the network with the program that Windows has for it.
Run: python tests/test_pc.py   (SOKOL_PC is the program). It changes the window's own settings and makes a share, so not on a computer that is in use."""
import base64, ctypes, http.server, json, os, pathlib, struct, subprocess, sys, tempfile, threading, time, unittest, winreg, zlib
from ctypes import wintypes as w

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from helper import Sokol, remove, until, write

PC = os.environ.get("SOKOL_PC") or os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "out", "sokol-iskanje.exe")
u, g = ctypes.WinDLL("user32"), ctypes.WinDLL("gdi32")
u.SendMessageW.argtypes = [w.HWND, w.UINT, w.WPARAM, w.LPVOID]
u.PostMessageW.argtypes = [w.HWND, w.UINT, w.WPARAM, w.LPARAM]
u.GetWindowTextW.argtypes = u.GetClassNameW.argtypes = [w.HWND, w.LPWSTR, ctypes.c_int]
u.GetWindowThreadProcessId.argtypes = [w.HWND, ctypes.POINTER(w.DWORD)]
for f in (u.GetWindowDC, g.CreateCompatibleDC, g.CreateCompatibleBitmap, g.SelectObject):
    f.restype = w.HANDLE
u.GetWindowDC.argtypes = [w.HWND]
g.CreateCompatibleDC.argtypes = [w.HANDLE]
g.CreateCompatibleBitmap.argtypes = [w.HANDLE, ctypes.c_int, ctypes.c_int]
g.SelectObject.argtypes = [w.HANDLE, w.HANDLE]
g.GetDIBits.argtypes = [w.HANDLE, w.HANDLE, w.UINT, w.UINT, w.LPVOID, w.LPVOID, w.UINT]
u.PrintWindow.argtypes = [w.HWND, w.HANDLE, w.UINT]
u.GetWindow.argtypes, u.GetWindow.restype = [w.HWND, w.UINT], w.HWND
u.GetWindowRect.argtypes = [w.HWND, ctypes.POINTER(w.RECT)]
CALLBACK = ctypes.WINFUNCTYPE(w.BOOL, w.HWND, w.LPARAM)
u.EnumWindows.argtypes, u.EnumChildWindows.argtypes = [CALLBACK, w.LPARAM], [w.HWND, CALLBACK, w.LPARAM]
MARK = "C:\\sokol-odprto.txt"


def text(h):
    b = ctypes.create_unicode_buffer(2000)
    u.SendMessageW(h, 0x0D, 2000, ctypes.cast(b, w.LPVOID))
    return b.value


def kind(h):
    b = ctypes.create_unicode_buffer(200)
    u.GetClassNameW(h, b, 200)
    return b.value


def windows(pid):
    l = []

    def each(h, _):
        p = w.DWORD()
        u.GetWindowThreadProcessId(h, ctypes.byref(p))
        if p.value == pid and u.IsWindowVisible(h):
            l.append(h)
        return True
    u.EnumWindows(CALLBACK(each), 0)
    return l


def children(h):
    l = []
    u.EnumChildWindows(h, CALLBACK(lambda c, _: l.append(c) or True), 0)
    return l


def picture(h, name):
    """prints the window as a PNG into the log, between two marks"""
    r = w.RECT()
    u.GetWindowRect(h, ctypes.byref(r))
    x, y = r.right - r.left, r.bottom - r.top
    dc = u.GetWindowDC(h)
    m = g.CreateCompatibleDC(dc)
    b = g.CreateCompatibleBitmap(dc, x, y)
    g.SelectObject(m, b)
    u.PrintWindow(h, m, 2)
    data = ctypes.create_string_buffer(x * y * 4)
    g.GetDIBits(m, b, 0, y, data, struct.pack("<IiiHHIIiiII", 40, x, -y, 1, 32, 0, 0, 0, 0, 0, 0), 0)
    px = data.raw
    rows = b"".join(b"\0" + bytes(v for i in range(k * x * 4, (k + 1) * x * 4, 4) for v in (px[i + 2], px[i + 1], px[i])) for k in range(y))
    part = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d))
    png = b"\x89PNG\r\n\x1a\n" + part(b"IHDR", struct.pack(">IIBBBBB", x, y, 8, 2, 0, 0, 0)) + part(b"IDAT", zlib.compress(rows, 9)) + part(b"IEND", b"")
    print(f"<<PNG {name} {base64.b64encode(png).decode()} PNG>>", flush=True)


def until_value(what, seconds=5):
    until(what, seconds, "a value")
    return what()


class Pc(unittest.TestCase):
    def setUp(self):
        self.top = os.path.realpath(tempfile.mkdtemp(prefix="sokol-pc-", dir="C:\\"))
        self.d = os.path.join(self.top, "Naročila")
        self.addCleanup(remove, self.top)
        for i in range(60):
            write(os.path.join(self.d, "2026", f"N26-{i // 12:04d} Peskalni stroj", "RISBE", f"{1500 + i}-10-{i % 12:02d} {('Plošča', 'Nosilec', 'Žleb')[i % 3]}{('.dwg', '.pdf', '.step')[i % 3]}"), "x" * i * 700)
        write(os.path.join(self.d, "2026", "N26-0003 Peskalni stroj", "Ponudba & cene, 100 % (č š ž).sokoltest"))
        write(os.path.join(self.d, "2026", "N26-0003 Peskalni stroj", "program.cmd"), f"echo x > {MARK}")
        subprocess.run(["net", "share", "SokolTest=" + self.d, "/grant:everyone,full"], check=True, capture_output=True)
        self.addCleanup(subprocess.run, ["net", "share", "SokolTest", "/delete", "/y"], capture_output=True)
        self.share = f"\\\\{os.environ['COMPUTERNAME']}\\SokolTest"
        # a kind of file that only this test has, and a program for it that writes down what it was given
        with winreg.CreateKey(winreg.HKEY_CURRENT_USER, "Software\\Classes\\.sokoltest\\shell\\open\\command") as k:
            winreg.SetValue(k, "", winreg.REG_SZ, f'"{sys.executable}" -X utf8 -c "import sys; open(r\'{MARK}\', \'w\').write(sys.argv[1])" "%1"')
        if os.path.exists(MARK):
            os.remove(MARK)
        self.memory = os.path.join(os.environ["APPDATA"], "Sokol", "iskanje.txt")
        if os.path.exists(self.memory):
            os.remove(self.memory)
        self.server = Sokol(self.d, "", port=8098, shares={"narocila": self.share})
        self.addCleanup(self.server.stop)

    def start(self):
        self.p = subprocess.Popen([PC])
        self.addCleanup(self.p.kill)
        until(lambda: windows(self.p.pid), 30, "a window")

    def main(self):
        return next(h for h in windows(self.p.pid) if text(h).startswith("SOKOL – ") and "nastavitve" not in text(h))

    def dialog(self):
        """a question or a message over the window; not the settings"""
        for h in windows(self.p.pid):
            if kind(h) == "#32770" or u.GetWindow(h, 4) and "nastavitve" not in text(h) and any(text(c) in ("Da", "V redu") for c in children(h)):
                return h

    def answer(self, button):
        """presses "Da", "Ne" or "V redu" in it"""
        h = self.dialog()
        u.PostMessageW(next(c for c in children(h) if text(c) == button and u.IsWindowVisible(c)), 0xF5, 0, 0)
        until(lambda: not u.IsWindow(h), 5, "the question closes")

    def click(self, name, parent=None):
        """presses a button of the window by its words"""
        u.PostMessageW(next(c for c in children(parent or self.main()) if text(c) == name and u.IsWindowVisible(c)), 0xF5, 0, 0)

    def settings(self):
        """opens the settings from the menu under the falcon"""
        r = w.RECT()
        u.GetWindowRect(next(c for c in children(self.main()) if text(c) == "Zavihki"), ctypes.byref(r))
        self.mouse(r.left + 30, (r.top + r.bottom) // 2)
        self.open_menu()
        self.press(0x28)
        self.press(0x0D)
        return until_value(lambda: next((h for h in windows(self.p.pid) if "nastavitve" in text(h)), None))

    def part(self, what):
        return next(c for c in children(self.main()) if what in kind(c).upper())

    def key(self, h, code):
        u.PostMessageW(h, 0x100, code, 0)
        u.PostMessageW(h, 0x101, code, 0)

    def type(self, s):
        u.SendMessageW(self.part("EDIT"), 0x0C, 0, ctypes.cast(ctypes.create_unicode_buffer(s), w.LPVOID))

    def first(self):
        """what is chosen in the list: its name is what a screen reader would say"""
        return u.SendMessageW(self.part("LISTVIEW"), 0x100C, ctypes.c_size_t(-1).value, 2)

    def rows(self):
        return u.SendMessageW(self.part("LISTVIEW"), 0x1004, 0, None)

    def test_window(self):
        # the first start asks for the server
        self.start()
        until(lambda: any("nastavitve" in text(h) for h in windows(self.p.pid)), 20, "the question for the server")
        d = next(h for h in windows(self.p.pid) if "nastavitve" in text(h))
        time.sleep(0.5)
        picture(d, "nastavitve")
        edit = next(c for c in children(d) if "EDIT" in kind(c).upper())
        ok = next(c for c in children(d) if text(c) == "V redu")
        u.SendMessageW(edit, 0x0C, 0, ctypes.cast(ctypes.create_unicode_buffer("ni to naslov"), w.LPVOID))
        u.PostMessageW(ok, 0xF5, 0, 0)
        until(lambda: any("ne more biti naslov" in text(c) for c in children(d)), 5, "a mistake is refused")
        u.SendMessageW(edit, 0x0C, 0, ctypes.cast(ctypes.create_unicode_buffer(" http://127.0.0.1/ "), w.LPVOID))
        u.PostMessageW(ok, 0xF5, 0, 0)
        until(lambda: self.rows() == 62, 10, "all files, the newest first")
        # typing
        self.type("n26-0003")
        until(lambda: self.rows() == 16, 5, "found")
        time.sleep(0.5)
        picture(self.main(), "iskanje")
        # Enter chooses the first one, the second Enter opens it. Enter comes at once, before the answer to the new words
        self.type("ponudba")
        self.key(self.part("EDIT"), 0x0D)
        until(lambda: self.rows() == 1 and self.first() == 0, 5)
        self.key(self.part("LISTVIEW"), 0x0D)
        until(lambda: pathlib.Path(MARK).read_text("utf-8"), 20, "opened in its program")
        got = pathlib.Path(MARK).read_text("utf-8")
        print("    opened: " + got)
        self.assertEqual(got.lower(), (self.share + "\\2026\\N26-0003 Peskalni stroj\\Ponudba & cene, 100 % (č š ž).sokoltest").lower())
        os.remove(MARK)
        # a program is not started without a question
        self.type("program.cmd")
        time.sleep(1)
        self.assertEqual(self.rows(), 1)
        self.key(self.part("EDIT"), 0x0D)
        until(lambda: self.first() == 0, 5)
        self.key(self.part("LISTVIEW"), 0x0D)
        until(self.dialog, 10, "the question")
        self.assertTrue(any("To je program" in text(c) for c in children(self.dialog())))
        picture(self.dialog(), "vprasanje-program")
        self.answer("Ne")
        time.sleep(1)
        self.assertFalse(os.path.exists(MARK))
        # a new file shows by itself
        self.type("sveze")
        until(lambda: self.rows() == 0, 5)
        write(os.path.join(self.d, "2026", "Sveže.dwg"))
        t = until(lambda: self.rows() == 1, 10, "a new file shows by itself")
        print(f"    a new file is in the window after {t:.1f} s")
        # the server goes away and comes back
        self.server.stop()
        until(lambda: any("ne odgovarja" in text(c) for c in children(self.main())), 15, "says that the server is away")
        self.server.start()
        until(lambda: self.rows() == 1, 20, "goes on by itself")
        # a second start only shows the first window
        q = subprocess.run([PC], timeout=20)
        self.assertEqual((q.returncode, self.p.poll()), (0, None))
        # the server is remembered
        u.PostMessageW(self.main(), 0x10, 0, 0)
        self.p.wait(10)
        self.start()
        until(lambda: self.rows() == 63, 15, "knows the server")
        u.PostMessageW(self.main(), 0x10, 0, 0)
        self.p.wait(10)

    def remembered(self):
        l = dict(x.split("=", 1) for x in pathlib.Path(self.memory).read_text("utf-8").splitlines() if "=" in x)
        return [x.split(":")[0] for x in l.get("stolpci", "").split(",")], l.get("razvrsti", "")

    def mouse(self, x, y, what="", to=None):
        """a real mouse: moves to a place, clicks (left, right) or drags to another place"""
        u.SetCursorPos(int(x), int(y))
        time.sleep(0.2)
        a, b = (8, 16) if what == "right" else (2, 4)
        u.mouse_event(a, 0, 0, 0, 0)
        time.sleep(0.1)
        if to:
            tx, ty = to if isinstance(to, tuple) else (to, y)
            for i in range(1, 21):
                u.SetCursorPos(int(x + (tx - x) * i / 20), int(y + (ty - y) * i / 20))
                time.sleep(0.02)
        u.mouse_event(b, 0, 0, 0, 0)
        time.sleep(0.4)

    def test_columns(self):
        os.makedirs(os.path.dirname(self.memory), exist_ok=True)
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write("streznik=127.0.0.1\n")
        self.start()
        until(lambda: self.rows() == 62, 20)
        r = w.RECT()

        def titles():
            u.GetWindowRect(self.part("HEADER"), ctypes.byref(r))
            return r.left, (r.top + r.bottom) // 2

        def count():
            return u.SendMessageW(self.part("HEADER"), 0x1200, 0, None)

        def choose(n):
            """the n-th line of the menu for the titles, with the keyboard"""
            before = set(windows(self.p.pid))
            x, y = titles()
            self.mouse(x + 100, y, "right")
            menu = until_value(lambda: next(iter(set(windows(self.p.pid)) - before), None))
            if n is None:
                return menu
            for _ in range(n):
                u.keybd_event(0x28, 0, 1, 0)
                u.keybd_event(0x28, 0, 3, 0)
                time.sleep(0.05)
            u.keybd_event(0x0D, 0, 0, 0)
            u.keybd_event(0x0D, 0, 2, 0)
            time.sleep(0.5)

        x, y = titles()
        self.assertEqual(count(), 4)
        # sorting: up, down, up
        self.mouse(x + 100, y)
        until(lambda: self.remembered()[1] == "ime:gor", 5)
        self.mouse(x + 100, y)
        until(lambda: self.remembered()[1] == "ime:dol", 5)
        self.mouse(x + 100, y)
        until(lambda: self.remembered()[1] == "ime:gor", 5)
        # the menu: "Ime" cannot be chosen, so the first arrow goes to it or to "Mapa"; the file says what happened
        picture(choose(None), "stolpci")
        u.keybd_event(0x1B, 0, 0, 0)
        u.keybd_event(0x1B, 0, 2, 0)
        time.sleep(0.5)
        self.assertEqual(count(), 4)
        choose(3)                                                       # Ime, Mapa, Vrsta
        until(lambda: count() == 5, 5, "Vrsta is shown")
        self.assertEqual(self.remembered()[0], ["ime", "mapa", "velikost", "spremenjeno", "vrsta"])
        choose(4)
        until(lambda: count() == 4, 5, "Velikost is hidden")
        self.assertEqual(self.remembered()[0], ["ime", "mapa", "spremenjeno", "vrsta"])
        # "Mapa" is dragged in front of "Ime"
        x, y = titles()
        self.mouse(x + 500, y, to=x + 20)
        time.sleep(1)
        picture(self.main(), "po-premiku")
        print("    after the move:", self.remembered(), self.widths(), [(kind(h), text(h)) for h in windows(self.p.pid)])
        until(lambda: self.remembered()[0] == ["mapa", "ime", "spremenjeno", "vrsta"], 5, "moved")
        self.type("n26-0003")
        until(lambda: self.rows() == 16, 5)
        time.sleep(0.5)
        picture(self.main(), "premaknjeno")
        # everything is there again after a new start
        u.PostMessageW(self.main(), 0x10, 0, 0)
        self.p.wait(10)
        self.start()
        until(lambda: self.rows() == 62, 20)
        self.assertEqual(count(), 4)
        u.PostMessageW(self.main(), 0x10, 0, 0)
        self.p.wait(10)
        self.assertEqual(self.remembered(), (["mapa", "ime", "spremenjeno", "vrsta"], "ime:gor"))
        # nonsense in the file does no harm
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write("streznik=127.0.0.1\nstolpci=x:1,velikost:abc,,velikost:5,mapa:99999999999\nrazvrsti=mapa\n")
        self.start()
        until(lambda: self.rows() == 62, 20)
        self.assertEqual(count(), 3)

    def widths(self):
        n = u.SendMessageW(self.part("HEADER"), 0x1200, 0, None)
        return [u.SendMessageW(self.part("LISTVIEW"), 0x101D, i, None) for i in range(n)]

    def test_column_widths(self):
        """In a narrow window size and date stay in sight; in a wide one everything is as before. The column with the names cannot be made so narrow that nothing can be read."""
        os.makedirs(os.path.dirname(self.memory), exist_ok=True)
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write("streznik=127.0.0.1\n")
        self.start()
        until(lambda: self.rows() == 62, 20)
        r = w.RECT()

        def room():
            u.GetClientRect(self.part("LISTVIEW"), ctypes.byref(r))
            return r.right
        for wide in (1000, 800, 640, 560):
            u.SetWindowPos(self.main(), None, 0, 0, wide, 500, 4)
            time.sleep(0.5)
            print(f"    {wide}: {self.widths()} in {room()}")
            picture(self.main(), f"sirina-{wide}")
            with self.subTest(wide=wide):
                self.assertLessEqual(sum(self.widths()), room())
                self.assertEqual(self.widths()[2:], [88, 155])
                self.assertGreater(self.widths()[0], 150)
                if wide >= 800:
                    self.assertEqual(self.widths()[0], 340)               # first the folder gives room
        u.SetWindowPos(self.main(), None, 0, 0, 1020, 500, 4)
        time.sleep(0.5)
        if room() >= 1013:
            self.assertEqual(self.widths(), [340, 430, 88, 155])
        # the name is pulled to nothing
        u.SetWindowPos(self.main(), None, 0, 0, 800, 500, 4)
        time.sleep(0.5)
        first = self.widths()[0]
        u.GetWindowRect(self.part("HEADER"), ctypes.byref(r))
        self.mouse(r.left + first - 1, (r.top + r.bottom) // 2, to=r.left + 5)
        time.sleep(0.5)
        least = self.widths()[0]
        print("    pulled to nothing:", least)
        self.assertTrue(80 < least < first, least)
        # the widths of the person are kept, not those of the narrow window
        u.PostMessageW(self.main(), 0x10, 0, 0)
        self.p.wait(10)
        with open(self.memory, encoding="utf-8") as f:
            line = next(x for x in f if x.startswith("stolpci="))
        self.assertEqual(line.strip(), f"stolpci=ime:{least},mapa:430,velikost:88,spremenjeno:155")

    def test_advice(self):
        """Nothing found: what to try depends on what was typed."""
        os.makedirs(os.path.dirname(self.memory), exist_ok=True)
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write("streznik=127.0.0.1\n")
        self.start()
        until(lambda: self.rows() == 62, 20)
        for typed, word in (("nosilc", "začetkom besede"), ("nosil*", "brez nje"), ("1606-10-02,1607-10-02", "svoj zavihek"), ("1606-10-02 ali 1607-10-02", "svoj zavihek")):
            with self.subTest(typed=typed):
                self.type(typed)
                until(lambda: any("Nič ni najdeno" in text(c) and word in text(c) for c in children(self.main())), 5)

    def press(self, *keys):
        """really pressed on the keyboard, together, for example Ctrl and C"""
        for k in keys:
            u.keybd_event(k, 0, 1 if k in (0x26, 0x28) else 0, 0)
        for k in reversed(keys):
            u.keybd_event(k, 0, 3 if k in (0x26, 0x28) else 2, 0)
        time.sleep(0.4)

    def clipboard(self, what):
        return subprocess.run(["powershell", "-NoProfile", "-STA", "-Command", "[Console]::OutputEncoding = [Text.Encoding]::UTF8; Add-Type -AssemblyName System.Windows.Forms; " + what], capture_output=True, check=True,
                              env={k: v for k, v in os.environ.items() if k.upper() != "PSMODULEPATH"}).stdout.decode("utf-8").strip().splitlines()

    def test_copy_and_paste(self):
        CTRL, SHIFT, DOWN = 0x11, 0x10, 0x28
        os.makedirs(os.path.dirname(self.memory), exist_ok=True)
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write("streznik=127.0.0.1\nrazvrsti=ime:gor\n")
        self.start()
        until(lambda: self.rows() == 62, 20)
        self.type("n26-0003 plosca")
        until(lambda: self.rows() == 4, 5)
        r = w.RECT()
        u.GetWindowRect(self.part("HEADER"), ctypes.byref(r))
        row = r.bottom + (r.bottom - r.top) // 2
        chosen = lambda: u.SendMessageW(self.part("LISTVIEW"), 0x1032, 0, None)
        drop = "[Windows.Forms.Clipboard]::GetFileDropList()"
        plain = "[Windows.Forms.Clipboard]::GetText()"
        names = ["1536-10-00 Plošča.dwg", "1539-10-03 Plošča.dwg", "1542-10-06 Plošča.dwg", "1545-10-09 Plošča.dwg"]
        full = [f"{self.share}\\2026\\N26-0003 Peskalni stroj\\RISBE\\{n}" for n in names]
        # one file
        self.mouse(r.left + 100, row)
        self.assertEqual(chosen(), 1)
        self.press(CTRL, ord("C"))
        self.assertEqual(self.clipboard(drop), full[:1])
        self.assertEqual(self.clipboard(plain), full[:1])
        # three files with Shift, and Windows itself pastes them into a folder
        self.press(SHIFT, DOWN)
        self.press(SHIFT, DOWN)
        self.assertEqual(chosen(), 3)
        self.press(CTRL, ord("C"))
        self.assertEqual(self.clipboard(drop), full[:3])
        to = os.path.join(self.top, "prilepljeno")
        os.mkdir(to)
        self.clipboard(f"(New-Object -ComObject Shell.Application).Namespace('{to}').Self.InvokeVerb('Paste'); for ($i = 0; $i -lt 40 -and (Get-ChildItem '{to}').Count -lt 3; $i++) {{ [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 250 }}")
        self.assertEqual(sorted(os.listdir(to)), names[:3])
        self.assertTrue(all(os.path.exists(x) for x in full), "copied, not moved")
        # everything; only the paths
        self.press(CTRL, ord("A"))
        self.assertEqual(chosen(), 4)
        self.press(CTRL, SHIFT, ord("C"))
        self.assertEqual(self.clipboard(plain), full)
        self.assertEqual(self.clipboard(drop), [])
        # keys that would change files do nothing
        self.press(CTRL, ord("X"))
        self.press(0x2E)
        self.press(0x71)
        time.sleep(0.5)
        self.assertTrue(all(os.path.exists(x) for x in full))
        self.assertEqual(self.clipboard(plain), full)
        # a copied number, pasted while the list is active, is searched for
        self.clipboard("[Windows.Forms.Clipboard]::SetText('1539-10-03')")
        self.press(CTRL, ord("V"))
        until(lambda: text(self.part("EDIT")) == "1539-10-03" and self.rows() == 1, 5)
        # the usual keys in the box: all, cut, paste
        self.press(CTRL, ord("A"))
        self.press(CTRL, ord("X"))
        self.assertEqual((text(self.part("EDIT")), self.clipboard(plain)), ("", ["1539-10-03"]))
        self.press(CTRL, ord("V"))
        self.press(CTRL, ord("V"))
        self.assertEqual(text(self.part("EDIT")), "1539-10-031539-10-03")

    def row_of_tabs(self):
        """[(name, box on the screen, in front?)] as a screen reader sees it, and the places of the buttons + and ⌄"""
        script = r"""param($h) [Console]::OutputEncoding = [Text.Encoding]::UTF8
Add-Type -ReferencedAssemblies Accessibility -TypeDefinition @'
using System; using System.Runtime.InteropServices; using Accessibility;
public static class Reader {
    [DllImport("oleacc")] static extern int AccessibleObjectFromWindow(IntPtr h, uint what, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IAccessible a);
    public static void Read(long h) {
        var id = typeof(IAccessible).GUID; IAccessible row; Marshal.ThrowExceptionForHR(AccessibleObjectFromWindow((IntPtr)h, 0xFFFFFFFC, ref id, out row));
        for (int i = 1; i <= row.accChildCount; i++) {
            var c = (IAccessible)row.get_accChild(i); int x = 0, y = 0, w = 0, z = 0, state = (int)c.get_accState(0);
            if ((state & 0x10000) == 0) c.accLocation(out x, out y, out w, out z, 0);
            Console.WriteLine("{0}|{1};{2};{3};{4}|{5}|{6}", c.get_accRole(0), x, y, x + w, y + z, (state & 2) != 0 ? 1 : 0, c.get_accName(0));
        }
    }
}
'@
[Reader]::Read($h)"""
        f = os.path.join(self.top, "zavihki.ps1")
        with open(f, "w", encoding="utf-8-sig") as o:
            o.write(script)
        h = next(c for c in children(self.main()) if text(c) == "Zavihki")
        out = subprocess.run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", f, str(h)], capture_output=True, env={k: v for k, v in os.environ.items() if k.upper() != "PSMODULEPATH"})
        tabs, buttons = [], {}
        for l in out.stdout.decode("utf-8").splitlines():
            what, box, on, name = l.split("|", 3)
            box = tuple(int(x) for x in box.split(";"))
            if what == "37":                                           # a tab
                tabs.append((name, box, on == "1"))
            else:
                buttons[name] = box
        self.assertTrue(tabs, out.stdout.decode("utf-8") + out.stderr.decode("utf-8", "replace"))
        return tabs, buttons

    def open_menu(self):
        try:
            return until_value(lambda: next((h for h in windows(self.p.pid) if text(h) == "" and "Window" in kind(h)), None))
        except AssertionError:
            print([(kind(h), text(h)) for h in windows(self.p.pid)])
            picture(u.GetDesktopWindow(), "zaslon")
            f = os.path.join(self.top, "zaslon.png")
            self.clipboard(f"Add-Type -AssemblyName System.Drawing; $b = New-Object Drawing.Bitmap 1024, 768; [Drawing.Graphics]::FromImage($b).CopyFromScreen(0, 0, 0, 0, $b.Size); $b.Save('{f}')")
            print(f"<<PNG zaslon2 {base64.b64encode(pathlib.Path(f).read_bytes()).decode()} PNG>>", flush=True)
            raise

    def test_tabs(self):
        CTRL, SHIFT, TAB, DOWN = 0x11, 0x10, 0x09, 0x28
        os.makedirs(os.path.dirname(self.memory), exist_ok=True)
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write("streznik=127.0.0.1\nrazvrsti=ime:gor\n")
        self.start()
        until(lambda: self.rows() == 62, 20)
        if "HARNESS_OUT" in os.environ and not any(text(c) == "Zavihki" for c in children(self.main())):
            self.skipTest("this version (0.1.0) has no tabs yet")
        u.SetWindowPos(self.main(), None, 10, 10, 960, 600, 4)          # the screen of the test computer is only 1024 wide
        time.sleep(0.5)
        r = w.RECT()
        u.GetWindowRect(self.part("HEADER"), ctypes.byref(r))
        line = r.bottom - r.top
        word = lambda: text(self.part("EDIT"))
        names = lambda: [x[0] for x in self.row_of_tabs()[0]]
        place = lambda i: ((lambda b: (b[0] + 30, (b[1] + b[3]) // 2))(self.row_of_tabs()[0][i][1]))
        cross = lambda i: ((lambda b: (b[2] - (b[3] - b[1]) // 2, (b[1] + b[3]) // 2))(self.row_of_tabs()[0][i][1]))
        middle = lambda b: ((b[0] + b[2]) // 2, (b[1] + b[3]) // 2)
        self.assertEqual(self.row_of_tabs()[0][0][0::2], ("Novo iskanje", True))
        # the first search, with the fifth file chosen
        self.type("n26-0003")
        until(lambda: self.rows() == 16, 5)
        self.mouse(r.left + 100, r.bottom + line * 4)
        chosen = self.first()
        self.assertGreater(chosen, 0)
        # the second tab: empty, and the keyboard is in the box
        self.press(CTRL, ord("T"))
        until(lambda: word() == "" and self.rows() == 62, 5)
        for k in "PLOSCA":
            self.press(ord(k))
        until(lambda: self.rows() == 20, 5)
        self.mouse(r.left + 100, (r.top + r.bottom) // 2)               # another order, only here
        until(lambda: self.remembered()[1] == "ime:dol", 5)
        time.sleep(0.5)
        self.assertEqual(names(), ["n26-0003", "plosca"])
        picture(self.main(), "zavihki")
        # back: everything as it was, and the keyboard is in the list
        self.press(CTRL, TAB)
        self.assertEqual((word(), self.rows(), self.first()), ("n26-0003", 16, chosen))
        self.press(DOWN)
        self.assertEqual(self.first(), chosen + 1)
        self.press(CTRL, TAB)
        self.press(CTRL, TAB)
        self.press(SHIFT, DOWN)                                         # two rows, from the chosen one on
        self.assertEqual((self.first(), u.SendMessageW(self.part("LISTVIEW"), 0x1032, 0, None)), (chosen + 1, 2))
        self.press(CTRL, SHIFT, TAB)
        self.assertEqual((word(), self.rows()), ("plosca", 20))
        # typed and changed to the other tab at once, before the answer: it does not come into the wrong tab
        for _ in range(5):
            self.type("nosilec 1501")
            self.press(CTRL, TAB)
            self.assertEqual((word(), self.rows()), ("n26-0003", 16))
            self.press(CTRL, TAB)
            until(lambda: word() == "nosilec 1501" and self.rows() == 1, 5)
            self.type("plosca")
            until(lambda: self.rows() == 20, 5)
        # with the mouse: a new one, change, move, close
        self.mouse(*middle(self.row_of_tabs()[1]["Nov zavihek"]))
        until(lambda: word() == "" and self.rows() == 62, 5)
        self.type("a & b")
        self.assertEqual(names(), ["n26-0003", "plosca", "a & b"])
        self.mouse(*place(0))
        until(lambda: word() == "n26-0003", 5)
        x, y = place(0)
        self.mouse(x, y, to=self.row_of_tabs()[0][2][1][2] - 10)
        self.assertEqual(names(), ["plosca", "a & b", "n26-0003"])
        self.assertEqual((word(), self.row_of_tabs()[0][2][2]), ("n26-0003", True))
        self.mouse(*cross(1))
        self.assertEqual(names(), ["plosca", "n26-0003"])
        self.assertEqual(word(), "n26-0003")
        # closed and brought back with the keys
        self.press(CTRL, ord("W"))
        self.assertEqual((names(), word()), (["plosca"], "plosca"))
        self.press(CTRL, SHIFT, ord("T"))
        until(lambda: word() == "n26-0003" and self.rows() == 16, 5)
        self.press(CTRL, SHIFT, ord("T"))
        until(lambda: word() == "a & b", 5)
        self.press(CTRL, ord("1"))
        self.assertEqual(word(), "plosca")
        self.press(CTRL, ord("9"))
        self.assertEqual(word(), "a & b")
        # many
        for i in range(17):
            self.press(CTRL, ord("T"))
            self.type(f"N26-{i:04d} Peskalni stroj, zelo dolgo iskanje")
        time.sleep(1)
        tabs, buttons = self.row_of_tabs()
        self.assertEqual(len(tabs), 20)
        picture(self.main(), "zavihki-veliko")
        here = [x for x in tabs if x[1][2]]
        print(f"    of 20 tabs {len(here)} have a place")
        self.assertTrue(3 < len(here) < 20 and tabs[-1][2] and tabs[-1][1][2], "the one in front can be seen")
        u.GetWindowRect(self.main(), ctypes.byref(r))
        for _, b, _ in here + [("", b, 0) for b in buttons.values()]:
            self.assertTrue(r.left <= b[0] < b[2] <= r.right, (b, r.left, r.right))
        for a, b in zip(here, here[1:]):
            self.assertLessEqual(a[1][2], b[1][0] + 1)
        self.mouse(*middle(buttons["Vsi zavihki"]))
        menu = self.open_menu()
        picture(menu, "zavihki-vsi")
        self.press(DOWN)
        self.press(0x0D)
        until(lambda: word() == "plosca" and self.rows() == 20, 5, "the first one from the menu")
        # all are there after a new start; the server is away meanwhile and comes back
        before = names()
        u.PostMessageW(self.main(), 0x10, 0, 0)
        self.p.wait(10)
        self.server.stop()
        self.start()
        until(lambda: any("ne odgovarja" in text(c) for c in children(self.main())), 15)
        self.assertEqual((names(), word()), (before, "plosca"))
        u.SetWindowPos(self.main(), None, 10, 10, 960, 600, 4)
        self.press(CTRL, ord("2"))
        self.assertEqual((word(), self.rows()), ("n26-0003", 0))
        self.server.start()
        until(lambda: self.rows() == 16, 20)
        # close all others, then the last one: it stays and is empty
        self.mouse(*place(0), "right")
        picture(self.open_menu(), "zavihki-meni")
        self.press(0x26)                                                # the last line of the menu
        self.press(0x0D)
        until(lambda: names() == ["plosca"] and self.rows() == 20, 10)
        self.press(CTRL, ord("W"))
        until(lambda: names() == ["Novo iskanje"] and self.rows() == 62, 5)
        self.type("n26-0003")
        until(lambda: self.rows() == 16, 5)
        u.PostMessageW(self.main(), 0x10, 0, 0)
        self.p.wait(10)
        # one alone begins empty; nonsense in the file does no harm
        for nonsense, want in (("", ["Novo iskanje"]), ("zavihki=[[[[\nzavihek=x\n", ["Novo iskanje"]), ('zavihki=[["a","xyz","abc:dol"],7,["b"],["c",1,2],["plosca","pdf","velikost:dol"]]\nzavihek=99\n', ["a", "plosca · PDF"])):
            with open(self.memory, "a", encoding="utf-8") as f:
                f.write(nonsense)
            self.start()
            until(lambda: self.rows() > 0, 20)
            self.assertEqual(names(), want)
            self.assertIsNone(self.dialog())
            u.PostMessageW(self.main(), 0x10, 0, 0)
            self.p.wait(10)

    def test_title_bar(self):
        """The tabs lie in the title bar. Everything that Windows does with a title still works there."""
        os.makedirs(os.path.dirname(self.memory), exist_ok=True)
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write("streznik=127.0.0.1\n")
        self.start()
        until(lambda: self.rows() == 62, 20)
        if "HARNESS_OUT" in os.environ and not any(text(c) == "Zavihki" for c in children(self.main())):
            self.skipTest("this version (0.1.0) has no tabs yet")
        h = self.main()
        u.SetWindowPos(h, None, 40, 60, 800, 500, 4)
        time.sleep(0.5)

        def place(x=h):
            r = w.RECT()
            u.GetWindowRect(x, ctypes.byref(r))
            return r.left, r.top, r.right, r.bottom
        row = next(c for c in children(h) if text(c) == "Zavihki")
        hit = lambda x, y: u.SendMessageW(h, 0x84, 0, ctypes.c_void_p((y & 0xFFFF) << 16 | (x & 0xFFFF)))
        l, t, r, b = place(row)
        self.assertEqual(place()[:2] + place()[2:], (40, 60, 840, 560))
        self.assertEqual(t, 60, "nothing is above the tabs")
        high = b - t
        button = 46
        self.assertEqual(high, 48)
        y = t + high // 2
        # what Windows is told about the places: 8, 9, 20 the buttons (9 also brings up the choice of places in Windows 11), 2 the title, 1 the falcon with its menu, 12 the edge
        self.assertEqual([hit(x, y) for x in (r - 5 * button // 2, r - 3 * button // 2, r - button // 2, r - 4 * button, l + 20)], [8, 9, 20, 2, 1])
        self.assertEqual((hit(l + 200, t + 1), hit(l + 60, y)), (12, 1))
        empty = r - 4 * button
        picture(h, "naslov")
        # moving
        self.mouse(empty, y, to=empty + 60)
        self.assertEqual(place(), (100, 60, 900, 560))
        self.mouse(empty + 60, y, to=empty)
        self.assertEqual(place(), (40, 60, 840, 560))
        # double click: the whole screen, and back; the size must not change with the times
        time.sleep(1)
        for i in range(3):
            u.SetCursorPos(empty, y)
            time.sleep(0.7)
            for what in (2, 4, 2, 4):
                u.mouse_event(what, 0, 0, 0, 0)
                time.sleep(0.05)
            until(lambda: u.IsZoomed(h), 5, "the whole screen")
            time.sleep(0.7)
            l2, t2, r2, b2 = place(row)
            self.assertEqual((l2, t2, r2), (0, 0, u.GetSystemMetrics(0)))
            if i == 0:
                picture(h, "naslov-cel-zaslon")
            self.assertEqual(hit(200, 0), 1, "at the very edge of the screen it is still the tab")
            self.mouse(r2 - 3 * button // 2, high // 2)                 # the middle button
            until(lambda: not u.IsZoomed(h), 5, "the usual size")
            time.sleep(0.7)
            self.assertEqual(place(), (40, 60, 840, 560))
        for _ in range(3):
            self.mouse(r - 5 * button // 2, y)
            until(lambda: u.IsIconic(h), 5, "minimized")
            u.ShowWindow(h, 9)
            until(lambda: not u.IsIconic(h), 5)
            time.sleep(0.7)
            self.assertEqual((place(), place(row)), ((40, 60, 840, 560), (l, t, r, b)))
        # higher at the top edge
        self.mouse(l + 300, t + 1, to=(l + 300, t - 29))
        self.assertEqual(place(), (40, 30, 840, 560))
        # the menu of Windows
        t, y = 30, 30 + high // 2
        self.mouse(empty, y, "right")
        until(lambda: any(kind(c) == "#32768" for c in windows(self.p.pid)), 5, "the menu")
        self.press(0x1B)
        until(lambda: not any(kind(c) == "#32768" for c in windows(self.p.pid)), 5, "no menu")
        # the menu of the program, with the mouse and with F10
        self.mouse(l + 20, y)
        picture(self.open_menu(), "meni")
        self.press(0x1B)
        self.press(0x79)
        self.open_menu()
        self.press(0x26)                                                # the last line: about
        self.press(0x0D)
        until(self.dialog, 10, "about the program")
        time.sleep(0.3)
        picture(self.dialog(), "o-programu")
        self.answer("V redu")
        # pressed on a button and let go beside it: nothing
        self.mouse(r - button // 2, y, to=empty)
        self.assertIsNone(self.p.poll())
        self.assertFalse(u.IsZoomed(h) or u.IsIconic(h))
        self.assertEqual(place(), (40, 30, 840, 560))
        # over the red button
        u.SetCursorPos(r - button // 2, y)
        time.sleep(0.5)
        picture(h, "naslov-zapri")
        self.mouse(r - button // 2, y)
        self.p.wait(10)

    def test_big_letters(self):
        """Somebody has set letters twice as big in Windows. Also in the smallest window no tab may lie under the buttons of the window."""
        os.makedirs(os.path.dirname(self.memory), exist_ok=True)
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write("streznik=127.0.0.1\nzavihki=" + str([[f"N26-000{i} Peskalni stroj", "", ""] for i in range(6)]).replace("'", '"') + "\nzavihek=3\n")
        size = 40 + 5 * 92                                              # NONCLIENTMETRICS: numbers, and between them five fonts of 92 bytes that begin with their height
        b = ctypes.create_string_buffer(size + 4)
        struct.pack_into("<I", b, 0, size + 4)
        self.assertTrue(u.SystemParametersInfoW(0x29, size + 4, b, 0))
        old = ctypes.create_string_buffer(b.raw, size + 4)
        self.addCleanup(u.SystemParametersInfoW, 0x2A, size + 4, old, 0)
        for at in (24, 124, 224, 316, 408):
            struct.pack_into("<i", b, at, struct.unpack_from("<i", b, at)[0] * 2)
        self.assertTrue(u.SystemParametersInfoW(0x2A, size + 4, b, 0))
        self.start()
        until(lambda: self.rows() == 12 + 4, 20)
        if "HARNESS_OUT" in os.environ and not any(text(c) == "Zavihki" for c in children(self.main())):
            self.skipTest("only since version 0.2.0")
        h = self.main()
        u.SetWindowPos(h, None, 0, 0, 100, 100, 4)
        time.sleep(0.7)
        picture(h, "crke-200-odstotkov")
        r = w.RECT()
        u.GetWindowRect(next(c for c in children(h) if text(c) == "Zavihki"), ctypes.byref(r))
        y = (r.top + r.bottom) // 2
        self.assertGreater(r.bottom - r.top, 50, "the letters are not bigger")
        first = next(x for x in range(r.left, r.right) if u.SendMessageW(h, 0x84, 0, ctypes.c_void_p(y << 16 | x)) == 8)       # where the button for minimizing begins
        tabs, buttons = self.row_of_tabs()
        print(f"    window {r.right - r.left} wide, buttons from {first - r.left}, tabs {[x[1] for x in tabs if x[1][2]]}, {buttons}")
        self.assertTrue(tabs[3][2] and tabs[3][1][2], "the one in front can be seen")
        for box in [x[1] for x in tabs] + list(buttons.values()):
            self.assertLessEqual(box[2], first - 20)

    def names(self, h):
        """the name of a control as older (MSAA) and newer (UI Automation) screen readers get it. Not with the UIAutomationClient of PowerShell: that one gives the typed text as the name of a box."""
        f = os.path.join(self.top, "ime.ps1")
        with open(f, "w", encoding="utf-8-sig") as o:
            o.write(r"""param($h) [Console]::OutputEncoding = [Text.Encoding]::UTF8
Add-Type -ReferencedAssemblies Accessibility -TypeDefinition @'
using System; using System.Runtime.InteropServices; using Accessibility;
[ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IAuto { void a(); void b(); void c(); [PreserveSig] int ElementFromHandle(IntPtr h, out IElement e); }
[ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IElement { void a(); void b(); void c(); void d(); void e(); void f(); void g(); [PreserveSig] int GetCurrentPropertyValue(int id, [MarshalAs(UnmanagedType.Struct)] out object v); }
public static class Reader {
    [DllImport("oleacc")] static extern int AccessibleObjectFromWindow(IntPtr h, uint what, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IAccessible a);
    public static void Read(long h) {
        var id = typeof(IAccessible).GUID; IAccessible a; Marshal.ThrowExceptionForHR(AccessibleObjectFromWindow((IntPtr)h, 0xFFFFFFFC, ref id, out a)); Console.WriteLine(a.get_accName(0));
        var u = (IAuto)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("ff48dba4-60ef-4201-aa87-54103eef594e"))); IElement e; object v;
        Marshal.ThrowExceptionForHR(u.ElementFromHandle((IntPtr)h, out e)); Marshal.ThrowExceptionForHR(e.GetCurrentPropertyValue(30005, out v)); Console.WriteLine(v);
    }
}
'@
[Reader]::Read($h)""")
        r = subprocess.run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", f, str(h)], capture_output=True, env={k: v for k, v in os.environ.items() if k.upper() != "PSMODULEPATH"})
        print("    names:", r.stdout.decode("utf-8").splitlines(), r.stderr.decode("utf-8", "replace")[:300])
        return r.stdout.decode("utf-8").splitlines()

    def test_a_beginner(self):
        """What the first trial with the harness found: a whole path in the box, a hint that did not fit, a box without a name for a screen reader."""
        os.makedirs(os.path.dirname(self.memory), exist_ok=True)
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write("streznik=127.0.0.1\n")
        self.start()
        until(lambda: self.rows() == 62, 20)
        if "HARNESS_OUT" in os.environ and not any(text(c) == "Zavihki" for c in children(self.main())):
            self.skipTest("only since version 0.2.0")
        self.type(f'"{self.share}\\2026\\N26-0003 Peskalni stroj\\Ponudba & cene, 100 % (č š ž).sokoltest"')
        until(lambda: self.rows() == 1, 5)
        self.assertEqual(self.names(self.part("EDIT")), ["Išči", "Išči"])
        u.SetWindowPos(self.main(), None, 10, 10, 560, 320, 4)
        r = w.RECT()
        u.GetWindowRect(self.part("HEADER"), ctypes.byref(r))
        self.mouse(r.left + 100, r.bottom + 8)
        self.press(0x2E)
        time.sleep(0.5)
        picture(self.main(), "najmanjse-okno")

    def test_hidden_files(self):
        """Backup copies and temporary files are not shown, but counted. One click shows them, the menu of a file hides one more ending, and the settings bring everything back."""
        os.makedirs(os.path.dirname(self.memory), exist_ok=True)
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write("streznik=127.0.0.1\n")
        for n in ("Skoba.dwg", "Skoba.bak", "Skoba 2.BAK", "Skoba.sv$", "Skoba.dwl", "Skoba.log", "Skoba.lck"):
            write(os.path.join(self.d, n))
        self.start()
        until(lambda: self.rows() == 62 + 3, 20)
        says = lambda x: any(x in text(c) and u.IsWindowVisible(c) for c in children(self.main()))
        kept = lambda: dict(x.split("=", 1) for x in pathlib.Path(self.memory).read_text("utf-8").splitlines() if "=" in x).get("skrij")
        self.type("skoba")
        until(lambda: self.rows() == 3 and says("Najdenih: 3") and says("Skritih: 4"), 5)
        picture(self.main(), "skritih-4")
        self.click("Pokaži")
        until(lambda: self.rows() == 7 and says("Prikazane so tudi skrite"), 5)
        time.sleep(0.3)
        picture(self.main(), "skrite-prikazane")
        self.click("Skrij")
        until(lambda: self.rows() == 3, 5)
        self.click("Pokaži")
        until(lambda: self.rows() == 7, 5)
        self.type("skoba ")                                             # other words: hidden again
        until(lambda: self.rows() == 3, 5)
        # the kinds of files, as buttons
        self.click("DWG, DXF")
        until(lambda: self.rows() == 1 and not says("Skritih"), 5)
        self.click("Vse")
        until(lambda: self.rows() == 3, 5)
        # from the menu of a file: not for a drawing
        r = w.RECT()

        def menu_of(name):
            self.type(name)
            until(lambda: self.rows() == 1, 5)
            u.GetWindowRect(self.part("HEADER"), ctypes.byref(r))
            self.mouse(r.left + 100, r.bottom + 12, "right")
            return self.open_menu()
        m = menu_of("skoba.dwg")
        u.GetWindowRect(m, ctypes.byref(r))
        low = r.bottom - r.top
        picture(m, "meni-risba")
        self.press(0x1B)
        m = menu_of("skoba.lck")
        u.GetWindowRect(m, ctypes.byref(r))
        self.assertGreater(r.bottom - r.top, low + 20, "one line more")
        picture(m, "meni-skrij")
        self.press(0x26)
        self.press(0x26)                                                # from below: columns, then this line
        self.press(0x0D)
        until(lambda: self.rows() == 0 and says("Skritih: 1"), 5)
        self.assertEqual(kept(), "kopije zacasne .lck")
        self.type("skoba")
        until(lambda: self.rows() == 2 and says("Skritih: 5"), 5)
        # the settings: another ending, a mistake, and nothing hidden any more
        d = self.settings()
        self.click("Skrite datoteke", d)
        time.sleep(0.5)
        picture(d, "nastavitve-skrite")
        others = next(c for c in children(d) if "EDIT" in kind(c).upper() and u.IsWindowVisible(c))
        self.assertEqual(text(others), ".lck")
        write_ = lambda x: u.SendMessageW(others, 0x0C, 0, ctypes.cast(ctypes.create_unicode_buffer(x), w.LPVOID))
        write_("a:b")
        self.click("V redu", d)
        until(lambda: any("ni končnica" in text(c) and u.IsWindowVisible(c) for c in children(d)), 5)
        picture(d, "nastavitve-koncnica-napaka")
        write_("*.LOG, lck")
        self.click("V redu", d)
        until(lambda: self.rows() == 1 and says("Skritih: 6"), 5)
        self.assertEqual(kept(), "kopije zacasne .log .lck")
        d = self.settings()
        self.click("Skrite datoteke", d)
        time.sleep(0.5)
        for c in [c for c in children(d) if "Varnostne" in text(c) or "Začasne" in text(c)]:
            u.PostMessageW(c, 0xF5, 0, 0)
        others = next(c for c in children(d) if "EDIT" in kind(c).upper() and u.IsWindowVisible(c))
        write_("")
        time.sleep(0.3)
        self.click("V redu", d)
        until(lambda: self.rows() == 7 and not says("Skritih"), 5)
        self.assertEqual(kept(), "nic")
        u.PostMessageW(self.main(), 0x10, 0, 0)
        self.p.wait(10)
        self.start()
        until(lambda: self.rows() == 69, 15, "still nothing is hidden")

    def test_older_server(self):
        """A server before version 0.3.0 does not know "hide" and sends everything. The window then leaves the files out itself and says how many."""
        class Old(http.server.BaseHTTPRequestHandler):
            def do_POST(self):
                self.rfile.read(int(self.headers["Content-Length"]))
                names = ["Skoba.dwg", "Skoba.bak", "Skoba.TMP", "mapa.bak"]
                a = {"found": 4, "files": 10, "dirs": 1, "change": 7, "listing": False, "ms": 1, "version": "0.2.0", "folders": [{"name": "narocila", "share": "\\\\streznik\\Narocila"}],
                     "items": [{"f": 0, "p": n, "d": True} if n[0] == "m" else {"f": 0, "p": n, "s": 5, "t": "2026-12-01T08:15:30Z"} for n in names]}
                b = json.dumps(a).encode()
                self.send_response(200)
                self.send_header("Content-Length", str(len(b)))
                self.end_headers()
                self.wfile.write(b)

            def log_message(self, *a):
                pass
        s = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Old)
        threading.Thread(target=s.serve_forever, daemon=True).start()
        self.addCleanup(s.shutdown)
        os.makedirs(os.path.dirname(self.memory), exist_ok=True)
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write(f"streznik=127.0.0.1:{s.server_port}\n")
        self.start()
        until(lambda: self.rows() == 2, 20, "the drawing and the folder")
        self.type("skoba")
        says = lambda x: any(x in text(c) and u.IsWindowVisible(c) for c in children(self.main()))
        until(lambda: says("Najdenih: 2") and says("Skritih: 2"), 5)
        self.click("Pokaži")
        until(lambda: self.rows() == 4 and says("Najdenih: 4"), 5)

    def test_questions(self):
        """Many files at once are opened only after a yes. Enter alone, Esc and the cross mean no."""
        os.makedirs(os.path.dirname(self.memory), exist_ok=True)
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write("streznik=127.0.0.1\n")
        for i in range(6):
            write(os.path.join(self.d, f"skupaj {i}.sokoltest"))
        self.start()
        until(lambda: self.rows() == 68, 20)
        self.type("skupaj")
        until(lambda: self.rows() == 6, 5)
        r = w.RECT()
        u.GetWindowRect(self.part("HEADER"), ctypes.byref(r))
        self.mouse(r.left + 100, r.bottom + 12)
        self.press(0x11, ord("A"))
        for i, no in enumerate((lambda: self.press(0x0D), lambda: self.press(0x1B), lambda: self.answer("Ne"))):
            self.press(0x0D)
            until(self.dialog, 5, "a question")
            time.sleep(0.4)
            if not i:
                picture(self.dialog(), "vprasanje-vse")
            no()
            until(lambda: not self.dialog(), 5)
            time.sleep(0.5)
            self.assertFalse(os.path.exists(MARK), i)
        self.press(0x0D)
        until(self.dialog, 5, "a question")
        self.answer("Da")
        until(lambda: os.path.exists(MARK), 20, "opened")
        # a file that is gone
        time.sleep(3)
        self.type("skupaj 3")
        until(lambda: self.rows() == 1, 5)
        self.server.stop()                                              # so that the list does not notice it
        os.remove(os.path.join(self.d, "skupaj 3.sokoltest"))
        self.mouse(r.left + 100, r.bottom + 12)
        self.press(0x0D)
        until(self.dialog, 20, "a message")
        time.sleep(0.4)
        self.assertTrue(any("ne morem odpreti" in text(c) for c in children(self.dialog())))
        picture(self.dialog(), "sporocilo-ni-datoteke")
        self.press(0x0D)
        until(lambda: not self.dialog(), 5)

    def test_the_place_of_the_folder_changes(self):
        """If the server suddenly says that the files are somewhere else, nothing is opened there before the person says yes."""
        os.makedirs(os.path.dirname(self.memory), exist_ok=True)
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write("streznik=127.0.0.1\nmapa:127.0.0.1:narocila=N:\\\n")
        self.start()
        until(self.dialog, 20, "the question")
        self.assertTrue(any(self.share in text(c) for c in children(self.dialog())))
        picture(self.dialog(), "vprasanje-mapa")
        self.answer("Ne")
        self.type("ponudba")
        until(lambda: self.rows() == 1, 5)
        self.key(self.part("EDIT"), 0x0D)
        time.sleep(0.5)
        self.key(self.part("LISTVIEW"), 0x0D)
        until(self.dialog, 10, "says that it cannot be opened")
        time.sleep(1)
        picture(self.dialog(), "sporocilo-ni-poti")
        self.assertFalse(os.path.exists(MARK))


if __name__ == "__main__":
    unittest.main(verbosity=2)
