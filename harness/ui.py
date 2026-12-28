"""What the harness scripts share: driving the window like a person, taking pictures, and measuring whether everything is where it should be."""
import base64, contextlib, ctypes, glob, io, json, os, struct, subprocess, sys, time, unittest, zlib
from ctypes import wintypes as w

from common import CLEAN, HERE, OUT, note, until      # noqa: F401
ctypes.windll.user32.SetProcessDPIAware()          # before anything else: all places in real pixels
import winreg
import test_pc as t                                # the window driver of the ordinary tests

u, g = t.u, t.g
MARK = t.MARK
g.CreateFontW.restype = w.HANDLE
g.DeleteObject.argtypes = [w.HANDLE]
u.DrawTextW.argtypes = [w.HANDLE, w.LPCWSTR, ctypes.c_int, ctypes.POINTER(w.RECT), w.UINT]
u.SendMessageTimeoutW.argtypes = [w.HWND, w.UINT, w.WPARAM, w.LPARAM, w.UINT, w.UINT, ctypes.POINTER(ctypes.c_size_t)]
u.SetWindowPos.argtypes = [w.HWND, w.HWND, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int, w.UINT]
u.ShowWindow.argtypes = [w.HWND, ctypes.c_int]
u.GetClientRect.argtypes = [w.HWND, ctypes.POINTER(w.RECT)]
u.ClientToScreen.argtypes = [w.HWND, ctypes.POINTER(w.POINT)]
DPI = g.GetDeviceCaps(u.GetDC(None), 88)
for _f in ("Barlow-Regular", "Barlow-Medium", "Barlow-SemiBold", "BarlowSemiCondensed-SemiBold"):      # the letters that the window has in itself, only for this process
    g.AddFontResourceExW(os.path.join(HERE, "..", "pc", "fonts", _f + ".ttf"), 0x10, None)
USUAL, STRONG, TITLE = "Barlow", "Barlow SemiBold", "Barlow Semi Condensed SemiBold"
KINDS = ("Vse", "Mape", "DWG, DXF", "STEP", "PDF", "Slike", "Dokumenti")
LETTERS = 1.0                                      # how much bigger than usual Windows writes its texts now (class BigLetters in h_ui.py)


def shot(h, name):
    """a picture of a window: a PNG file in the output folder; on GitHub also in the log, from where shots_from_log.py can take it"""
    b = io.StringIO()
    with contextlib.redirect_stdout(b):
        t.picture(h, name)
    os.makedirs(os.path.join(OUT, "pictures"), exist_ok=True)
    with open(os.path.join(OUT, "pictures", name + ".png"), "wb") as f:
        f.write(base64.b64decode(b.getvalue().split()[2]))
    if os.environ.get("GITHUB_ACTIONS"):
        print(b.getvalue().strip(), flush=True)


def pixels(name):
    """the colors of a picture that shot() has made: rows of (red, green, blue)"""
    with open(os.path.join(OUT, "pictures", name + ".png"), "rb") as f:
        b = f.read()
    wide, at, data = struct.unpack(">I", b[16:20])[0], 8, b""
    while at < len(b):
        n = struct.unpack(">I", b[at:at + 4])[0]
        if b[at + 4:at + 8] == b"IDAT":
            data += b[at + 8:at + 8 + n]
        at += n + 12
    data, line = zlib.decompress(data), wide * 3 + 1
    return [[tuple(data[i:i + 3]) for i in range(y + 1, y + line, 3)] for y in range(0, len(data), line)]


def screen(name):
    """a picture of the whole screen, for a case that has failed: often something else was in front of the window"""
    os.makedirs(os.path.join(OUT, "pictures"), exist_ok=True)
    file = os.path.join(OUT, "pictures", name + ".png")
    subprocess.run(["powershell", "-NoProfile", "-Command", "Add-Type -AssemblyName System.Drawing, System.Windows.Forms; $r = [Windows.Forms.SystemInformation]::VirtualScreen; $b = New-Object Drawing.Bitmap $r.Width, $r.Height; "
                    f"[Drawing.Graphics]::FromImage($b).CopyFromScreen($r.Location, [Drawing.Point]::Empty, $r.Size); $b.Save('{file}')"], capture_output=True, env=CLEAN, timeout=60)
    print(f"    picture of the whole screen: {name}.png; in front: »{t.text(u.GetForegroundWindow())}«")
    if os.environ.get("GITHUB_ACTIONS") and os.path.exists(file):
        with open(file, "rb") as f:
            print(f"<<PNG {name} {base64.b64encode(f.read()).decode()} PNG>>", flush=True)


def tree(h):
    r = subprocess.run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", os.path.join(HERE, "uia.ps1"), "-Window", str(h)], capture_output=True, env=CLEAN, timeout=90)
    try:
        return json.loads(r.stdout.decode("utf-8"))
    except ValueError:
        raise RuntimeError("no answer from UI Automation: " + r.stderr.decode("utf-8", "replace")[:500])


def measure(text, size=15, face=STRONG, width=None):
    """(width, height) that this text needs in the window. size: in pixels on a screen without scaling, as in pc/Ui.cs"""
    dc = u.GetDC(None)
    f = g.CreateFontW(-round(size * LETTERS * DPI / 96), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, face)
    old = g.SelectObject(dc, f)
    r = w.RECT(0, 0, width or 0, 0)
    u.DrawTextW(dc, text, -1, ctypes.byref(r), 0x400 | 0x800 | (0x10 if width else 0x20))       # only measure, "&" is a letter
    g.SelectObject(dc, old)
    g.DeleteObject(f)
    u.ReleaseDC(None, dc)
    return r.right, r.bottom


def client(h):
    r, p = w.RECT(), w.POINT(0, 0)
    u.GetClientRect(h, ctypes.byref(r))
    u.ClientToScreen(h, ctypes.byref(p))
    return p.x, p.y, p.x + r.right, p.y + r.bottom


def inside(a, b, by=1):
    return a[0] >= b[0] - by and a[1] >= b[1] - by and a[2] <= b[2] + by and a[3] <= b[3] + by


def overlap(a, b):
    x, y = min(a[2], b[2]) - max(a[0], b[0]), min(a[3], b[3]) - max(a[1], b[1])
    return (x, y) if x > 1 and y > 1 else None


def bottom_line(h):
    """the box of the line at the bottom of the main window; None in another window"""
    if not any(t.text(c) == "Zavihki" for c in t.children(h)):
        return None
    x, y, r, b = client(h)
    return x, b - int(32 * LETTERS * DPI / 96), r, b


def layout(h, headers=True):
    """All mistakes in the layout of a window, in words. An empty list is good.

    Looked at: is every control inside the window, do two controls lie over each other, is a text longer or higher than its button or label."""
    e, bad, area = tree(h), [], client(h)
    skip, own = set(), not t.text(h).startswith("Harness ")          # the windows of h_self.py have the ordinary letters of Windows
    for x in e:                                     # parts of Windows itself: title bar, scroll bars, the arrow of the list of kinds, rows
        if x["parent"] in skip or x["type"] in ("TitleBar", "ScrollBar", "Thumb") or x["parent"] >= 0 and e[x["parent"]]["type"] in ("ComboBox", "DataItem", "ListItem", "Edit"):
            skip.add(x["i"])
    seen = [x for x in e if x["i"] not in skip and x["box"] and x["i"] and not x["off"] and x["box"][2] > x["box"][0]]
    say = lambda x: f"{x['type']} »{x['name'][:60]}« {x['box']}"
    low = bottom_line(h)
    above = lambda x: {x["parent"]} | (above(e[x["parent"]]) if x["parent"] >= 0 else set())
    if not any(x["type"] in ("Button", "Edit", "Text") for x in seen):
        raise RuntimeError("no button, field or text is seen in the window, so nothing can be checked: " + str([(x["type"], x["name"][:30]) for x in e[:12]]))
    single = [x for x in seen if x["type"] in ("Edit", "ComboBox", "Button", "RadioButton", "Text", "CheckBox")]
    for x in single:
        if not inside(x["box"], area):
            bad.append(f"outside the window {area}: {say(x)}")
    for i, a in enumerate(single):
        for b in single[i + 1:]:
            o = overlap(a["box"], b["box"])
            if o and a["i"] not in above(b) and b["i"] not in above(a):
                bad.append(f"lie over each other by {o[0]} x {o[1]} pixels: {say(a)} and {say(b)}")
    for x in seen:
        wide, high = x["box"][2] - x["box"][0], x["box"][3] - x["box"][1]
        name = x["name"]
        if x["type"] in ("Button", "RadioButton") and name:
            a, b = measure(name, 14 if high < 30 * LETTERS * DPI / 96 else 15, TITLE if name in KINDS else STRONG) if own else measure(name, 12, "Segoe UI")
            if a + 6 > wide or b > high:
                bad.append(f"text does not fit into the button: needs {a} x {b}, has {wide} x {high}: {say(x)}")
        elif x["type"] == "Text" and name and own and low and x["box"][1] >= low[1]:
            a, b = measure(name, 14, USUAL)
            if a > wide + 2:
                bad.append(f"text at the bottom is cut off: needs {a}, has {wide}: {say(x)}")
        elif x["type"] == "Text" and name:
            a, b = measure(name, 14, USUAL, wide + 2) if own else measure(name, 12, "Segoe UI", wide + 2)      # titles are bigger; whether they fit, the pictures show
            if a > wide + 2 or b > high + 2:
                bad.append(f"text does not fit into its place: needs {a} x {b}, has {wide} x {high}: {say(x)}")
        elif x["type"] == "HeaderItem" and headers:
            a = measure(name.rstrip(" ▲▼"), 14, TITLE)[0] + int((35 if name[-1:] in "▲▼" else 20) * LETTERS * DPI / 96)
            if a > wide:
                bad.append(f"column title is cut off: needs {a}, has {wide}: {say(x)}")
    return bad


def row_mistakes(row, tabs, buttons, places, need):
    """All mistakes in the row of tabs, in words.

    row: its box; tabs: [(name, box, in front?)], a box of zeros has no place now; buttons: {name: box};
    places: {what Windows is told: (first x, last x)} with 2 free place, 8 minimize, 9 maximize, 20 close; need: width of the shortest title that must be readable"""
    bad = []
    here = [(n, b) for n, b, _ in tabs if b[2]]
    for x, what in ((8, "minimize"), (9, "maximize"), (20, "close")):
        if x not in places or places[x][1] - places[x][0] < (row[3] - row[1]) * 0.8:
            bad.append(f"the button {what} is missing or too narrow: {places.get(x)}")
    if all(x in places for x in (8, 9, 20)):
        if not places[8][1] < places[9][0] <= places[9][1] < places[20][0]:
            bad.append(f"the buttons of the window are not in their order: {places}")
        if row[2] - places[20][1] > 4:
            bad.append("the button for closing is not in the corner")
        for n, b in here + list(buttons.items()):
            if b[2] > places[8][0]:
                bad.append(f"»{n[:30]}« {b} lies under the buttons of the window, which begin at {places[8][0]}")
    if 2 not in places or places[2][1] - places[2][0] < 20:
        bad.append("no free place to take hold of the window")
    if sum(on for _, _, on in tabs) != 1 or not next((b[2] for _, b, on in tabs if on), 0):
        bad.append("the tab in front cannot be seen")
    everything = here + list(buttons.items())
    for i, (n, b) in enumerate(everything):
        if not inside(b, row):
            bad.append(f"»{n[:30]}« {b} is outside the row {row}")
        for m, c in everything[i + 1:]:
            if overlap(b, c):
                bad.append(f"»{n[:30]}« {b} and »{m[:30]}« {c} lie over each other")
    for n, b in here:
        if b[2] - b[0] < need + (b[3] - b[1]) * 0.9:                   # the place for the × and the edge
            bad.append(f"»{n[:30]}« is so narrow ({b[2] - b[0]}) that an order number cannot be read")
    if len(here) < len(tabs) and "Vsi zavihki" not in buttons:
        bad.append("not all tabs have a place, and there is no arrow that shows all")
    return bad


def alive(h, ms=3000):
    """does the window answer (or does Windows write "Not responding")"""
    r = ctypes.c_size_t()
    return bool(u.SendMessageTimeoutW(h, 0, 0, 0, 2, ms, ctypes.byref(r)))


# The driver of the ordinary tests without its tests: start, type, key, press, mouse, rows, first, dialog, main, part ...
Driver = type("Driver", (unittest.TestCase,), {k: v for k, v in vars(t.Pc).items() if not k.startswith("test") and k not in ("__dict__", "__weakref__")})


class Window(Driver):
    """62 made-up files behind a network share, a running SOKOL, and the window. Every opening of a file is written into a file of its own (MARK and a number)."""
    remember = "streznik=127.0.0.1\n"

    def setUp(self):
        Driver.setUp(self)
        with winreg.CreateKey(winreg.HKEY_CURRENT_USER, "Software\\Classes\\.sokoltest\\shell\\open\\command") as k:
            winreg.SetValue(k, "", winreg.REG_SZ, f'"{os.path.join(os.path.dirname(sys.executable), "pythonw.exe")}" -X utf8 -c "import os, sys; open(r\'{MARK}\' + str(os.getpid()), \'w\').write(sys.argv[1])" "%1"')
        if self.remember is not None:
            os.makedirs(os.path.dirname(self.memory), exist_ok=True)
            with open(self.memory, "w", encoding="utf-8") as f:
                f.write(self.remember)
        self.forget_opened()
        self.addCleanup(self.close_all)

    def _callTestMethod(self, method):
        try:
            method()
        except unittest.SkipTest:
            raise
        except BaseException:
            with contextlib.suppress(Exception):
                screen("failed-" + self.id().split(".", 1)[1])
            raise

    def close_all(self):
        subprocess.run(["taskkill", "/F", "/IM", "sokol-iskanje.exe"], capture_output=True)
        self.no_questions()

    def no_questions(self):
        """closes "Select an app to open this file": Windows asks it for a drawing when no program for drawings is installed, and then it lies over everything"""
        subprocess.run(["taskkill", "/F", "/IM", "OpenWith.exe"], capture_output=True)

    def open(self, rows=62):
        self.no_questions()
        self.start()
        until(lambda: self.rows() == rows, 30, "the window with all files")
        return self.main()

    def opened(self):
        l = []
        for n in glob.glob(MARK + "*"):
            with contextlib.suppress(OSError), open(n, encoding="utf-8") as f:
                l.append(f.read())
        return [x for x in l if x]

    def forget_opened(self):
        for n in glob.glob(MARK + "*"):
            os.remove(n)

    def size(self, x, y):
        u.SetWindowPos(self.main(), None, 0, 0, int(x * DPI / 96), int(y * DPI / 96), 4)
        time.sleep(0.5)

    def good_layout(self, h, name, **k):
        bad = layout(h, **k)
        shot(h, name)
        self.assertEqual(bad, [], f"see the picture {name}.png")

    def row_place(self, n):
        """a place on the screen in the n-th row, from 0"""
        r = w.RECT()
        u.GetWindowRect(self.part("HEADER"), ctypes.byref(r))
        return r.left + 60, r.bottom + int((n + 0.5) * 26 * LETTERS * DPI / 96)

    def message(self):
        """the text of the question or message that is open, or None"""
        d = self.dialog()
        return " ".join(t.text(c) for c in t.children(d) if t.text(c) and u.IsWindowVisible(c)) if d else None

    def answer(self, button):
        """presses "Da", "Ne" or "V redu" in the question that is open"""
        Driver.answer(self, button)

    def screen_text(self):
        """everything that is written in the window now"""
        return " | ".join(x["name"] for x in tree(self.main()) if x["type"] == "Text" and x["name"])

    def tap(self, key, times=1):
        for _ in range(times):
            u.keybd_event(key, 0, 1 if key in (0x26, 0x28) else 0, 0)
            u.keybd_event(key, 0, 3 if key in (0x26, 0x28) else 2, 0)
            time.sleep(0.02)

    def kinds(self):
        """[(words, box)] of the buttons for the kinds of files that can be seen now: seven, or in a narrow window one"""
        l = []
        for c in t.children(self.main()):
            if t.text(c) in KINDS and "BUTTON" in t.kind(c).upper() and u.IsWindowVisible(c):
                r = w.RECT()
                u.GetWindowRect(c, ctypes.byref(r))
                l.append((t.text(c), (r.left, r.top, r.right, r.bottom)))
        return l

    def has_tabs(self):
        return any(t.text(c) == "Zavihki" for c in t.children(self.main()))

    def hit(self, x, y):
        """what Windows is told about this place of the screen: 1 inside, 2 title, 3 icon, 8 minimize, 9 maximize, 20 close, 10 to 17 the edges"""
        return u.SendMessageW(self.main(), 0x84, 0, ctypes.c_void_p((y & 0xFFFF) << 16 | (x & 0xFFFF)))

    def tab_mistakes(self):
        """everything that is wrong with the row of tabs now (nothing in version 0.1.0, which has none)"""
        if not self.has_tabs():
            return []
        r = w.RECT()
        u.GetWindowRect(next(c for c in t.children(self.main()) if t.text(c) == "Zavihki"), ctypes.byref(r))
        tabs, buttons = self.row_of_tabs()
        places = {}
        for x in range(r.left, r.right):
            k = self.hit(x, (r.top + r.bottom) // 2)
            places[k] = (places.get(k, (x,))[0], x)
        return row_mistakes((r.left, r.top, r.right, r.bottom), tabs, buttons, places, measure("N26-0001", 15.5, TITLE)[0])

    def broken(self):
        """the window in which Windows or .NET tells that the program has crashed, or None"""
        for h in t.windows(self.p.pid):
            if any(x in t.text(c) for c in [h, *t.children(h)] for x in ("Unhandled exception", "has stopped working", "Microsoft .NET Framework")):
                return h
        return None
