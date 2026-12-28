"""UI: everything stays where it should be, and no text goes over or out of its place. Cases L in CASES.md."""
import ctypes, os, time, unittest
from ctypes import wintypes as w

import ui
from ui import DPI, Window, client, layout, measure, note, shot, t, tree, u, until

SIZES = [(560, 320), (640, 400), (800, 500), (1000, 640), (560, 700), (1000, 320)]        # the smallest one that the window allows, and others


class Layout(Window):
    def places(self):
        """where the controls are: from the left, from the top, from the right, height"""
        x, y, r, b = client(self.main())
        e = tree(self.main())
        here = [(k["type"], "", k["box"]) for k in e if k["type"] in ("Edit", "Header") and k["box"] and not k["off"]]
        kinds = self.kinds()
        here += [("kind" if len(kinds) > 1 else "one button", *k) for k in kinds]
        return {(a, n): (q[0] - x, q[1] - y, r - q[2], q[3] - q[1]) for a, n, q in here}

    def test_every_size(self):
        self.open()
        self.type("n26-0003")
        until(lambda: self.rows() == 16, 5)
        for x, y in SIZES:
            with self.subTest(size=f"{x}x{y}"):
                self.size(x, y)
                self.good_layout(self.main(), f"size-{x}x{y}")
        with self.subTest(size="maximized"):
            u.ShowWindow(self.main(), 3)
            time.sleep(0.7)
            self.good_layout(self.main(), "size-maximized")

    def test_smaller_than_allowed(self):
        h = self.open()
        self.size(50, 50)
        r = w.RECT()
        u.GetWindowRect(h, ctypes.byref(r))
        self.assertGreaterEqual((r.right - r.left, r.bottom - r.top), (int(560 * DPI / 96), int(320 * DPI / 96)))
        self.good_layout(h, "size-smallest")

    def test_the_top_row_stays_in_place(self):
        """The box grows with the window; the kinds of files keep their distance from the right edge, at every size and after many changes. In a narrow window they are one button."""
        self.open()
        self.size(1000, 640)
        before = self.places()
        self.assertEqual(len([k for k in before if k[0] == "kind"]), 7)
        for x, y in SIZES:
            self.size(x, y)
            now = self.places()
            with self.subTest(size=f"{x}x{y}", what="kinds"):
                self.assertIn(len(self.kinds()), (1, 7))
            for k in set(before) & set(now):
                with self.subTest(size=f"{x}x{y}", control=k):
                    self.assertAlmostEqual(before[k][1], now[k][1], delta=1, msg="moved up or down")
                    if k[0] == "kind":
                        self.assertAlmostEqual(before[k][2], now[k][2], delta=1, msg="distance from the right edge")
                    elif k[0] == "Edit":
                        self.assertAlmostEqual(before[k][0], now[k][0], delta=1, msg="distance from the left edge")
        for i in range(30):
            u.SetWindowPos(self.main(), None, 0, 0, int((560 + i * 37 % 440) * DPI / 96), int((320 + i * 53 % 320) * DPI / 96), 4)
        self.size(1000, 640)
        self.assertEqual(before, self.places(), "not the same as before 30 changes of size")

    def test_every_state(self):
        """Every text that the window can show at the bottom and in the middle, in the smallest and in the usual size."""
        self.open()

        def look(name):
            for x, y in ((560, 320), (1000, 640)):
                with self.subTest(state=name, size=x):
                    self.size(x, y)
                    self.good_layout(self.main(), f"state-{name}-{x}")

        look("last-changed")
        self.type("nicesar takega ni")
        until(lambda: self.rows() == 0, 5)
        look("nothing-found")
        self.type("n26-0003")
        until(lambda: self.rows() == 16, 5)
        self.mouse(*self.row_place(2))
        for keys, name in (((0x11, ord("C")), "copied"), ((0x11, 0x10, ord("C")), "path-copied"), ((0x11, ord("A")), "all-chosen"), ((0x2E,), "delete-refused")):
            self.press(*keys)
            shown = self.screen_text()
            for x, y in ((560, 320), (1000, 640)):
                with self.subTest(state=name, size=x):
                    self.size(x, y)
                    self.press(*keys)                                     # the text at the bottom may have changed meanwhile
                    self.good_layout(self.main(), f"state-{name}-{x}")
            note(f"after {name} the window says: {shown}")
        self.server.stop()
        until(lambda: "ne odgovarja" in self.screen_text(), 25, "says that the server is away")
        look("server-away")

    def test_hidden_files_at_the_bottom(self):
        """The number of hidden files and the button beside it, together with every other text at the bottom, in the smallest and in the usual size."""
        for n in range(3):
            t.write(os.path.join(self.d, f"Skoba {n}.bak"))
        t.write(os.path.join(self.d, "Skoba.dwg"))
        self.open(63)
        self.type("skoba")
        until(lambda: self.rows() == 1, 5)
        for button, rows in (("Pokaži", 4), ("Skrij", 1)):
            for x, y in ((560, 320), (1000, 640)):
                with self.subTest(button=button, size=x):
                    self.size(x, y)
                    self.assertTrue(any(t.text(c) == button and u.IsWindowVisible(c) for c in t.children(self.main())), "the button is not there")
                    self.good_layout(self.main(), f"hidden-{rows}-{x}")
            self.click(button)
            until(lambda: self.rows() == rows, 5)
        self.type("skoba bak")
        until(lambda: self.rows() == 0, 5)
        for x, y in ((560, 320), (1000, 640)):
            self.size(x, y)
            self.good_layout(self.main(), f"hidden-everything-{x}")
        self.assertIn("je skrito", self.screen_text())

    def test_kinds_and_titles(self):
        """All choices of the list of kinds fit into it, and the titles of all columns with an arrow fit into their usual width."""
        self.open()
        kinds = ["Vse", "Mape", "DWG, DXF", "STEP", "PDF", "Slike", "Dokumenti"]
        self.size(560, 400)
        for i, text in enumerate(kinds):
            before = set(t.windows(self.p.pid))
            [(_, b)] = self.kinds()
            self.mouse((b[0] + b[2]) // 2, (b[1] + b[3]) // 2)
            m = t.until_value(lambda: next(iter(set(t.windows(self.p.pid)) - before), None))
            if not i:
                self.check_menu(m, "menu-kinds", kinds)
            self.tap(0x28, i + 1)
            self.tap(0x0D)
            time.sleep(0.5)
            with self.subTest(kind=text):
                self.assertEqual([x for x in layout(self.main()) if "button" in x], [])
                self.assertEqual([k[0] for k in self.kinds()], [text])
        self.size(1000, 640)
        self.click("Vse")
        time.sleep(0.5)
        for n in range(4):
            e = [x for x in tree(self.main()) if x["type"] == "HeaderItem" and x["box"] and not x["off"]]
            if n >= len(e):
                break
            b = e[n]["box"]
            self.mouse((b[0] + b[2]) // 2, (b[1] + b[3]) // 2)
            for _ in range(2):
                bad = [x for x in layout(self.main()) if "title" in x]
                with self.subTest(column=e[n]["name"]):
                    self.assertEqual(bad, [])
                self.mouse((b[0] + b[2]) // 2, (b[1] + b[3]) // 2)
            shot(self.main(), f"sorted-{n}")

    def menu_at(self, x, y):
        before = set(t.windows(self.p.pid))
        self.mouse(x, y, "right")
        return t.until_value(lambda: next(iter(set(t.windows(self.p.pid)) - before), None))

    def check_menu(self, m, name, lines):
        e = tree(m)
        items = [x for x in e if x["type"] == "MenuItem" and x["box"]]
        shot(m, name)
        self.assertEqual([x["name"] for x in items], lines)
        whole, screen = e[0]["box"], (0, 0, u.GetSystemMetrics(0), u.GetSystemMetrics(1))
        for i, x in enumerate(items):
            with self.subTest(line=x["name"]):
                self.assertTrue(whole[0] - 1 <= x["box"][0] and x["box"][2] <= whole[2] + 1 and whole[1] - 1 <= x["box"][1] and x["box"][3] <= whole[3] + 1, f"outside the menu: {x} {whole}")
                self.assertLessEqual(measure(x["name"])[0] + int(41 * ui.LETTERS * DPI / 96), x["box"][2] - x["box"][0] + 1, "text longer than the line")
                if i:
                    self.assertGreaterEqual(x["box"][1], items[i - 1]["box"][3] - 1, "lines lie over each other")
        self.assertTrue(whole[0] >= -1 and whole[1] >= -1 and whole[2] <= screen[2] + 1 and whole[3] <= screen[3] + 1, f"outside the screen: {whole} {screen}")

    def test_menus(self):
        """The menu of a file and the menu of the titles: every line whole, none over another, and never outside the screen, also in its corner."""
        self.open()
        self.size(800, 500)
        usual = ["Odpri", "Odpri mapo", "Kopiraj", "Kopiraj pot"]
        for words, name, more in (("plosca", "menu-drawing", []), ("ponudba", "menu-file", ["Ne pokaži več datotek .sokoltest"])):
            self.type(words)
            time.sleep(1)
            self.mouse(*self.row_place(0))
            self.check_menu(self.menu_at(*self.row_place(0)), name, usual + more + ["Stolpci"])
            self.tap(0x1B)
        self.type("")
        x, y, r, b = client(self.main())
        head = t.w.RECT()
        u.GetWindowRect(self.part("HEADER"), ctypes.byref(head))
        lines = ["Ime", "Mapa", "Vrsta", "Velikost", "Spremenjeno", "Najboljše ujemanje najprej", "Ponastavi stolpce"]
        self.check_menu(self.menu_at(head.left + 60, (head.top + head.bottom) // 2), "menu-titles", lines)
        self.tap(0x1B)
        wide, high = u.GetSystemMetrics(0), u.GetSystemMetrics(1)
        u.SetWindowPos(self.main(), None, wide - int(300 * DPI / 96), high - int(280 * DPI / 96), 0, 0, 5)
        time.sleep(0.5)
        u.GetWindowRect(self.part("HEADER"), ctypes.byref(head))
        self.check_menu(self.menu_at(wide - 40, (head.top + head.bottom) // 2), "menu-in-the-corner", lines)
        self.tap(0x1B)

    def test_long_names(self):
        """Very long names of files and folders are cut with dots inside their column and do not go over the next one. Judge the picture."""
        t.write(os.path.join(self.d, "Zelo dolgo ime naročila za poseben peskalni stroj s čistilno komoro in transporterjem " * 2, "Še daljše ime risbe z veliko besedami in številkami 1234-56-78 " * 3 + ".dwg"))
        self.start()
        until(lambda: self.rows() == 63, 30)
        self.type("daljse")
        until(lambda: self.rows() == 1, 5)
        self.good_layout(self.main(), "long-names")
        note("long-names.png: is the long name cut off inside its own column?")

    def test_message_boxes(self):
        """The questions of the window: whole text, on the screen, and Enter alone means no."""
        self.open()
        self.press(0x1B)
        self.mouse(*self.row_place(1))
        self.press(0x11, ord("A"))
        self.tap(0x0D)
        until(self.dialog, 10, "asks before it opens 62 files")
        d = self.dialog()
        shot(d, "question-open-all")
        self.assertIn("62", self.message())
        r = w.RECT()
        u.GetWindowRect(d, ctypes.byref(r))
        self.assertTrue(r.left >= 0 and r.top >= 0 and r.right <= u.GetSystemMetrics(0) and r.bottom <= u.GetSystemMetrics(1))
        time.sleep(0.3)
        self.assertEqual(layout(d), [])
        self.tap(0x0D)
        until(lambda: not self.dialog(), 5, "closed")
        time.sleep(1)
        self.assertEqual(self.opened(), [])


class FirstStart(Window):
    remember = None

    def test_settings(self):
        """The question for the server: its layout, also with the longer text after a mistake, and with a very long address."""
        self.start()
        box = lambda: next((h for h in t.windows(self.p.pid) if "nastavitve" in t.text(h)), None)
        until(box, 20)
        time.sleep(0.5)
        self.good_layout(box(), "settings")
        edit = next(c for c in t.children(box()) if "EDIT" in t.kind(c).upper())
        ok = next(c for c in t.children(box()) if t.text(c) == "V redu")
        for value, name in (("ni to naslov", "settings-mistake"), ("zelo-dolgo-ime-streznika-" * 8 + "!/", "settings-long")):
            u.SendMessageW(edit, 0x0C, 0, ctypes.cast(ctypes.create_unicode_buffer(value), w.LPVOID))
            u.PostMessageW(ok, 0xF5, 0, 0)
            until(lambda: any("ne more biti naslov" in t.text(c) for c in t.children(box())), 5)
            time.sleep(0.3)
            with self.subTest(state=name):
                self.good_layout(box(), name)
        self.click("Skrite datoteke", box())
        time.sleep(0.4)
        with self.subTest(state="hidden files"):
            self.good_layout(box(), "settings-hidden")
        u.PostMessageW(box(), 0x10, 0, 0)
        until(lambda: not box(), 5)
        with self.subTest(state="without a server"):
            self.good_layout(t.windows(self.p.pid)[0], "without-server")

    def test_long_server_name(self):
        """A long name of a server that does not answer: the message in the middle has to fit also into the smallest window."""
        os.makedirs(os.path.dirname(self.memory), exist_ok=True)
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write("streznik=zelo-dolgo-ime-streznika-ki-ga-ni.podjetje.example\n")
        self.start()
        until(lambda: "ne odgovarja" in self.screen_text(), 40)
        self.size(560, 320)
        self.good_layout(self.main(), "long-server-name")


class BigLetters(Window):
    """Somebody has set bigger letters in Windows (people who do not see well do). Everything has to grow with them."""

    class Metrics(ctypes.Structure):
        class Font(ctypes.Structure):
            _fields_ = [("height", w.LONG), ("rest", ctypes.c_byte * 88)]
        _fields_ = [("size", w.UINT), ("border", ctypes.c_int), ("scroll", ctypes.c_int * 2), ("caption", ctypes.c_int * 2), ("f1", Font), ("small", ctypes.c_int * 2), ("f2", Font),
                    ("menu", ctypes.c_int * 2), ("f3", Font), ("f4", Font), ("f5", Font), ("padding", ctypes.c_int)]

    def set(self, times):
        m = self.Metrics()
        m.size = ctypes.sizeof(m)
        if not u.SystemParametersInfoW(0x29, m.size, ctypes.byref(m), 0):
            self.skipTest("Windows does not tell its fonts")
        old = self.Metrics.from_buffer_copy(m)

        def back():
            ui.LETTERS = 1.0
            u.SystemParametersInfoW(0x2A, old.size, ctypes.byref(old), 0)
        self.addCleanup(back)
        for f in (m.f1, m.f2, m.f3, m.f4, m.f5):
            f.height = round(f.height * times)
        self.assertTrue(u.SystemParametersInfoW(0x2A, m.size, ctypes.byref(m), 0))       # only until signing out, and put back after the test
        ui.LETTERS = times

    def look(self, times):
        self.set(times)
        self.open()
        self.type("n26-0003")
        until(lambda: self.rows() == 16, 5)
        for x, y in ((560, 320), (1000, 640)):
            with self.subTest(letters=times, size=f"{x}x{y}"):
                self.size(x, y)
                self.good_layout(self.main(), f"letters-{int(times * 100)}-{x}")
        self.settings()
        box = lambda: next((h for h in t.windows(self.p.pid) if "nastavitve" in t.text(h)), None)
        until(box, 10)
        time.sleep(0.5)
        with self.subTest(letters=times, window="settings"):
            self.good_layout(box(), f"letters-{int(times * 100)}-settings")
        self.click("Skrite datoteke", box())
        time.sleep(0.5)
        with self.subTest(letters=times, window="hidden files"):
            self.good_layout(box(), f"letters-{int(times * 100)}-settings-hidden")

    def test_125_percent(self):
        """Letters 1.25 times as big: window and settings."""
        self.look(1.25)

    def test_150_percent(self):
        """Letters 1.5 times as big: window and settings."""
        self.look(1.5)

    def test_200_percent(self):
        """Letters twice as big: window and settings."""
        self.look(2.0)


class ForEverybody(Window):
    def test_names_for_a_screen_reader(self):
        """Every control that can be used has a name, so that a screen reader can say it."""
        self.open()
        for x in tree(self.main()):
            if x["type"] in ("ComboBox", "Button", "RadioButton", "DataGrid", "List", "Table") and x["box"] and not x["off"]:
                with self.subTest(control=x["type"], place=x["box"]):
                    self.assertTrue(x["name"].strip())
        old, new = self.names(self.part("EDIT"))                        # the reader above gives the typed text as the name of a box, so this one is asked in the way of a real screen reader
        self.assertEqual((old, new), ("Išči", "Išči"))
        self.type("plosca")
        self.size(560, 400)
        time.sleep(0.5)
        said = [self.names(c) for c in t.children(self.main()) if "BUTTON" in t.kind(c).upper() and u.IsWindowVisible(c)]
        self.assertIn(["Pobriši iskanje"] * 2, said)
        self.assertIn(["Vrsta datoteke: Vse"] * 2, said)

    def test_tab_key(self):
        """The Tab key goes through box, kinds and list, comes back to the box, and nothing is left out."""
        self.open()
        r = w.RECT()
        u.GetWindowRect(self.part("EDIT"), ctypes.byref(r))
        self.mouse(r.left + 40, (r.top + r.bottom) // 2)
        info = (ctypes.c_byte * 72)()
        seen = []
        for _ in range(5):
            ctypes.cast(info, ctypes.POINTER(w.DWORD))[0] = 72
            u.GetGUIThreadInfo(u.GetWindowThreadProcessId(self.main(), None), info)
            h = ctypes.cast(ctypes.byref(info, 16), ctypes.POINTER(ctypes.c_void_p))[0]
            seen.append(next((n for n in ("EDIT", "BUTTON", "LISTVIEW") if n in t.kind(h).upper()), "?"))
            self.tap(0x09)
            time.sleep(0.3)
        self.assertEqual(seen, ["EDIT", "BUTTON", "LISTVIEW", "EDIT", "BUTTON"])


if __name__ == "__main__":
    unittest.main(verbosity=2)
