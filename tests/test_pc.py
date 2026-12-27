"""The window for the computers, on a real Windows: it is started, typed into, and a file is opened over the network with the program that Windows has for it.
Run: python tests/test_pc.py   (SOKOL_PC is the program). It changes the window's own settings and makes a share, so not on a computer that is in use."""
import base64, ctypes, os, pathlib, struct, subprocess, sys, tempfile, time, unittest, winreg, zlib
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
        return next((h for h in windows(self.p.pid) if kind(h) == "#32770"), None)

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
        self.key(self.dialog(), 0x1B)
        u.PostMessageW(self.dialog(), 0x111, 7, 0)                      # No
        until(lambda: not self.dialog(), 5)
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

    def test_the_place_of_the_folder_changes(self):
        """If the server suddenly says that the files are somewhere else, nothing is opened there before the person says yes."""
        os.makedirs(os.path.dirname(self.memory), exist_ok=True)
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write("streznik=127.0.0.1\nmapa:127.0.0.1:narocila=N:\\\n")
        self.start()
        until(self.dialog, 20, "the question")
        self.assertTrue(any(self.share in text(c) for c in children(self.dialog())))
        u.PostMessageW(self.dialog(), 0x111, 7, 0)
        until(lambda: not self.dialog(), 5)
        self.type("ponudba")
        until(lambda: self.rows() == 1, 5)
        self.key(self.part("EDIT"), 0x0D)
        time.sleep(0.5)
        self.key(self.part("LISTVIEW"), 0x0D)
        until(self.dialog, 10, "says that it cannot be opened")
        time.sleep(1)
        self.assertFalse(os.path.exists(MARK))


if __name__ == "__main__":
    unittest.main(verbosity=2)
