"""The tabs and the title bar in which they lie (since version 0.2.0): places, colors, usual use and beginners. Cases T in CASES.md."""
import collections, ctypes, json, os, time, unittest
from ctypes import wintypes as w

import h_ui
from ui import DPI, Window, alive, client, layout, measure, note, pixels, shot, t, u, until

ENTER, ESC, DOWN, UP, TAB, CTRL, SHIFT = 0x0D, 0x1B, 0x28, 0x26, 0x09, 0x11, 0x10
MENU = ["Nov zavihek", "Podvoji zavihek", "Znova odpri zaprti zavihek", "Zapri zavihek", "Zapri druge zavihke"]


class Tabs(Window):
    """Helpers. It has no cases of its own."""

    def begin(self, words=(), active=0, rows=None):
        """the window as after the last time with these searches"""
        with open(self.memory, "w", encoding="utf-8") as f:
            f.write("streznik=127.0.0.1\n")
            if words:
                f.write("zavihki=" + json.dumps([[x, "", ""] for x in words]) + f"\nzavihek={active}\n")
        self.no_questions()
        self.start()
        until(lambda: any("Na seznamu" in x["name"] for x in h_ui.tree(self.main())) if rows is None else self.rows() == rows, 30, "the list")
        if not self.has_tabs():
            self.skipTest("this version of the window has no tabs")
        return self.main()

    def titles(self):
        return [x[0] for x in self.row_of_tabs()[0]]

    def word(self):
        return t.text(self.part("EDIT"))

    def middle(self, box):
        return (box[0] + box[2]) // 2, (box[1] + box[3]) // 2

    def cross(self, box):
        """the place of the × in a tab"""
        return box[2] - (box[3] - box[1]) // 2, (box[1] + box[3]) // 2

    def close(self):
        u.PostMessageW(self.main(), 0x10, 0, 0)
        self.p.wait(10)

    def good(self, name):
        bad = self.tab_mistakes() + layout(self.main(), headers=False)
        shot(self.main(), name)
        self.assertEqual(bad, [], f"see the picture {name}.png")


class Places(Tabs):
    def test_every_size(self):
        """With 1, 3 and 12 tabs, in seven sizes: no tab over another, over + or the arrow, or under the three buttons of the window; the one in front can be seen; an order number can be read; something is left to hold."""
        for n in (1, 3, 12):
            self.begin([f"N26-{i:04d} Peskalni stroj, zelo dolgo iskanje" for i in range(n)] if n > 1 else (), n - 1)
            for x, y in h_ui.SIZES:
                with self.subTest(tabs=n, size=f"{x}x{y}"):
                    self.size(x, y)
                    self.good(f"tabs-{n}-{x}x{y}")
            with self.subTest(tabs=n, size="maximized"):
                u.ShowWindow(self.main(), 3)
                time.sleep(0.7)
                self.good(f"tabs-{n}-maximized")
            self.close()

    def test_big_letters(self):
        """Letters 1.25, 1.5 and 2 times as big in Windows, in the smallest and in the usual size."""
        before = 1.0
        for times in (1.25, 1.5, 2.0):
            h_ui.BigLetters.set(self, times / before)
            h_ui.ui.LETTERS, before = times, times
            self.begin([f"N26-{i:04d} Peskalni stroj" for i in range(6)], 3)
            for x, y in ((560, 320), (1000, 640)):
                with self.subTest(letters=times, size=f"{x}x{y}"):
                    self.size(x, y)
                    self.good(f"tabs-letters-{int(times * 100)}-{x}")
            self.close()

    Metrics = h_ui.BigLetters.Metrics

    def test_colors(self):
        """The words on every color can be read (contrast at least 4.5, as the rules for accessible pages say), and the tab in front looks different from the others."""
        h = self.begin(["n26-0003", "plosca", "nosilec"], 1)
        self.size(1000, 640)
        u.SetCursorPos(5, u.GetSystemMetrics(1) - 5)                  # no tab under the mouse
        time.sleep(0.6)
        shot(h, "colors")
        px = pixels("colors")
        r = w.RECT()
        u.GetWindowRect(h, ctypes.byref(r))
        cut = lambda b: [c for y in range(b[1] - r.top, b[3] - r.top) for c in px[y][b[0] - r.left:b[2] - r.left]]

        def light(c):
            v = [x / 255 / 12.92 if x / 255 <= 0.03928 else ((x / 255 + 0.055) / 1.055) ** 2.4 for x in c]
            return 0.2126 * v[0] + 0.7152 * v[1] + 0.0722 * v[2]
        contrast = lambda a, b: (max(light(a), light(b)) + 0.05) / (min(light(a), light(b)) + 0.05)
        ground = lambda l: collections.Counter(l).most_common(1)[0][0]
        tabs = self.row_of_tabs()[0]
        status = next(x["box"] for x in h_ui.tree(h) if x["type"] == "StatusBar")
        for name, box in [(x[0], x[1]) for x in tabs] + [("the line at the bottom", status)]:
            part = cut(box)
            g = ground(part)
            best = max(contrast(g, c) for c in set(part))
            print(f"    {name}: ground {g}, contrast {best:.1f}")
            with self.subTest(text=name):
                self.assertGreaterEqual(best, 4.5)
        front, other = tabs[1][1], tabs[2][1]
        self.assertGreater(contrast(ground(cut(front)), ground(cut(other))), 1.5, "which tab is in front?")
        line = ground(cut((front[0] + 4, front[1], front[2] - 4, front[1] + 2)))
        self.assertGreater(sum(abs(a - b) for a, b in zip(line, ground(cut(front)))), 100, "the line on the tab in front")
        note("colors.png: is it clear which tab is in front? Is it pleasant to look at for a whole day?")

    def test_menus(self):
        """The menu of a tab and the menu with all tabs: whole lines, on the screen, also with 50 tabs."""
        self.begin(["n26-0003", "plosca & nosilec"], 1)
        self.size(800, 500)
        h_ui.Layout.check_menu(self, h_ui.Layout.menu_at(self, *self.middle(self.row_of_tabs()[0][0][1])), "menu-tab", MENU)
        self.tap(ESC)
        self.close()
        words = [f"N26-{i:04d} & stroj" for i in range(50)]
        self.begin(words, 0)
        self.size(800, 500)
        self.mouse(*self.middle(self.row_of_tabs()[1]["Vsi zavihki"]))
        m = self.open_menu()
        shot(m, "menu-50-tabs")
        r = w.RECT()
        u.GetWindowRect(m, ctypes.byref(r))
        self.assertTrue(r.top >= 0 and r.bottom <= u.GetSystemMetrics(1) and r.left >= 0 and r.right <= u.GetSystemMetrics(0), "outside the screen")
        self.tap(UP)                                                  # the last one, even if it cannot be seen at first
        self.tap(ENTER)
        until(lambda: self.word() == words[-1], 5, "the last tab from the menu")


class Usual(Tabs):
    def test_a_day_with_tabs(self):
        """Three orders in three tabs, only with the keyboard: every tab keeps its words, its list and the chosen file, and a file is opened from the second one."""
        self.begin(rows=62)
        r = w.RECT()
        u.GetWindowRect(self.part("EDIT"), ctypes.byref(r))
        self.mouse(r.left + 40, (r.top + r.bottom) // 2)
        for i, (words, rows) in enumerate((("n26-0003", 16), ("ponudba", 1), ("plosca", 20))):
            if i:
                self.press(CTRL, ord("T"))
                until(lambda: self.word() == "" and self.rows() == 62, 5, "an empty tab")
            self.type(words)
            until(lambda: self.rows() == rows, 5, words)
            self.tap(DOWN)
            time.sleep(0.3)
            self.tap(DOWN, i)
            time.sleep(0.3)
        chosen = self.first()
        self.press(CTRL, ord("2"))
        self.assertEqual((self.word(), self.rows()), ("ponudba", 1))
        self.tap(ENTER)
        until(lambda: len(self.opened()) == 1, 20, "opened from the second tab")
        self.press(CTRL, TAB)
        self.assertEqual((self.word(), self.rows(), self.first()), ("plosca", 20, chosen))
        self.assertEqual(self.titles(), ["n26-0003", "ponudba", "plosca"])

    def test_news_in_another_tab(self):
        """A file is saved while its search is in a tab that is not in front. It is there when the tab comes to the front."""
        self.begin(["zadnja novost", "plosca"], 1, rows=20)
        t.write(os.path.join(self.d, "2026", "zadnja novost.dwg"))
        time.sleep(6)
        self.press(CTRL, ord("1"))
        until(lambda: self.rows() == 1, 8, "the new file")

    def test_after_a_new_start(self):
        """Closes the window with three tabs: they are all there again, with the same one in front. With one tab the window begins empty."""
        self.begin(["n26-0003", "plosca", "a & b \"c\" = č š ž 🐦"], 1, rows=20)
        self.press(CTRL, ord("3"))
        before = self.titles()
        self.close()
        self.start()
        until(lambda: self.word().startswith("a & b"), 20)
        self.assertEqual(self.titles(), before)
        self.press(CTRL, ord("W"))
        self.press(CTRL, ord("W"))
        self.type("n26-0003")
        until(lambda: self.rows() == 16, 5)
        self.close()
        self.start()
        until(lambda: self.rows() == 62, 20, "one tab begins empty")

    def test_the_window_is_moved(self):
        """Takes the window by the empty place beside twelve tabs: the window moves, the tabs stay as they are."""
        h = self.begin([f"iskanje {i}" for i in range(12)], 4)
        self.size(800, 500)
        u.SetWindowPos(h, None, 30, 30, 0, 0, 5)
        time.sleep(0.4)
        before = self.titles()
        row = client(h)
        y = 30 + int(16 * DPI / 96)
        free = [x for x in range(row[0], row[2]) if self.hit(x, y) == 2]
        self.assertGreater(len(free), 20, "nothing to take hold of")
        x = free[len(free) // 2]
        self.mouse(x, y, to=(x + 40, y + 50))
        r = w.RECT()
        u.GetWindowRect(h, ctypes.byref(r))
        self.assertEqual((r.left, r.top), (70, 80))
        self.assertEqual(self.titles(), before)


class Novice(Tabs):
    def ok(self, why):
        self.assertIsNone(self.p.poll(), "the window has ended: " + why)
        self.assertTrue(alive(self.main()), "the window does not answer: " + why)
        self.assertIsNone(self.broken(), why)

    def test_closes_too_much(self):
        """Presses Ctrl+W again and again and closes with the mouse: the window itself stays, with one empty tab. Ctrl+Shift+T brings the searches back."""
        self.begin(["n26-0003", "plosca", "nosilec"], 0, rows=16)
        for _ in range(8):
            self.press(CTRL, ord("W"))
            self.ok("Ctrl+W")
        until(lambda: self.titles() == ["Novo iskanje"] and self.rows() == 62, 5)
        for _ in range(5):
            self.press(CTRL, SHIFT, ord("T"))
        time.sleep(0.5)
        self.assertTrue({"n26-0003", "plosca", "nosilec"} <= set(self.titles()), self.titles())
        for _ in range(12):                                           # clicks where the first cross was, although the tabs move under the mouse
            tabs = self.row_of_tabs()[0]
            if len(tabs) == 1:
                break
            self.mouse(*self.cross(tabs[0][1]))
            self.ok("clicks on ×")
        self.assertEqual(len(self.titles()), 1)

    def test_wrong_tab_closed(self):
        """Clicks × on a tab that is not in front: exactly that one goes, the one in front stays in front. The middle button does the same."""
        self.begin(["prvi", "drugi", "tretji", "plosca"], 3, rows=20)
        self.mouse(*self.cross(self.row_of_tabs()[0][1][1]))
        self.assertEqual((self.titles(), self.word()), (["prvi", "tretji", "plosca"], "plosca"))
        u.SetCursorPos(*self.middle(self.row_of_tabs()[0][0][1]))
        time.sleep(0.2)
        u.mouse_event(0x20, 0, 0, 0, 0)
        u.mouse_event(0x40, 0, 0, 0, 0)
        time.sleep(0.4)
        self.assertEqual((self.titles(), self.word(), self.rows()), (["tretji", "plosca"], "plosca", 20))

    def test_a_key_is_held(self):
        """Leaves the finger on Ctrl+T, then on Ctrl+W: only one tab is opened, only one is closed."""
        self.begin(["n26-0003", "plosca", "nosilec"], 0, rows=16)
        for key, n in ((ord("T"), 4), (ord("W"), 3)):
            u.keybd_event(CTRL, 0, 0, 0)
            for _ in range(40):
                u.keybd_event(key, 0, 0, 0)                           # Windows sends this while a key is held
                time.sleep(0.03)
            u.keybd_event(key, 0, 2, 0)
            u.keybd_event(CTRL, 0, 2, 0)
            time.sleep(0.4)
            with self.subTest(key=chr(key)):
                self.assertEqual(len(self.titles()), n)

    def test_too_many(self):
        """Opens one tab after another. At 50 the window says why there is no other, and it still works, also after a new start."""
        self.begin(rows=62)
        self.size(560, 320)
        for i in range(55):
            self.press(CTRL, ord("T"))
        self.assertEqual(len(self.titles()), 50)
        text = self.screen_text()
        note(f"at 50 tabs the window says: {text}")
        self.assertIn("50", text)
        self.good("tabs-50")
        self.type("plosca")
        until(lambda: self.rows() == 20, 5)
        self.close()
        self.start()
        until(lambda: self.word() == "plosca" and self.rows() == 20, 30, "all 50 are there again")
        self.assertEqual(len(self.titles()), 50)

    def test_impatient(self):
        """Changes tabs as quickly as possible while the searches are still running. In the end every tab has the list for its own words."""
        want = {"n26-0003": 16, "plosca": 20, "ponudba": 1, "nicesar takega ni": 0}
        self.begin(list(want), 0, rows=16)
        for i in range(120):
            u.keybd_event(CTRL, 0, 0, 0)
            u.keybd_event(TAB, 0, 0, 0)
            u.keybd_event(TAB, 0, 2, 0)
            u.keybd_event(CTRL, 0, 2, 0)
            time.sleep(0.01 * (i % 4))
        self.ok("120 changes")
        for i, (words, rows) in enumerate(want.items()):
            self.press(CTRL, ord("1") + i)
            time.sleep(1)
            with self.subTest(tab=words):
                self.assertEqual((self.word(), self.rows()), (words, rows))

    def test_drags_everywhere(self):
        """Drags a tab out of the window, into the list, over the buttons of the window, and drags files. Nothing is lost, nothing is closed."""
        h = self.begin(["prvi", "drugi", "tretji", "plosca"], 3, rows=20)
        self.size(900, 500)
        u.SetWindowPos(h, None, 60, 60, 0, 0, 5)
        time.sleep(0.4)
        a = client(h)
        for to in ((a[0] - 40, a[1] + 15), (a[0] + 300, a[1] + 300), (a[2] - 20, a[1] + 15), (a[0] + 200, max(0, a[1] - 40)), (a[2] + 30, a[3] + 30)):
            with self.subTest(to=to):
                self.mouse(*self.middle(self.row_of_tabs()[0][0][1]), to=to)
                self.ok("dragged")
                self.assertEqual(sorted(self.titles()), ["drugi", "plosca", "prvi", "tretji"])
                self.assertFalse(u.IsZoomed(h) or u.IsIconic(h))
        self.assertEqual(self.opened(), [])

    def test_double_clicks_on_a_tab(self):
        """Clicks everything twice, as on the desktop: a tab, + and the icon. No file is opened, and the window does not disappear."""
        self.begin(["n26-0003", "plosca"], 1, rows=20)
        tabs, buttons = self.row_of_tabs()
        for name, (x, y) in (("a tab", self.middle(tabs[0][1])), ("+", self.middle(buttons["Nov zavihek"]))):
            u.SetCursorPos(x, y)
            time.sleep(0.6)
            for e in (2, 4, 2, 4):
                u.mouse_event(e, 0, 0, 0, 0)
                time.sleep(0.05)
            time.sleep(0.5)
            self.ok("double click on " + name)
        note(f"a double click on + has opened {len(self.titles()) - 2} tabs")
        r = client(self.main())
        self.mouse(r[0] + 10, r[1] + 16)                              # the icon shows the menu of Windows
        self.mouse(r[0] + 10, r[1] + 16)
        time.sleep(0.5)
        self.tap(ESC, 2)
        if self.p.poll() is not None:
            note("a second click on the icon has closed the window, as Windows does with other programs")
        else:
            self.ok("double click on the icon")
        self.assertEqual(self.opened(), [])

    def test_server_away(self):
        """The server goes away while there are three tabs. In every tab the window says so, and afterwards every tab is right again by itself."""
        want = {"n26-0003": 16, "plosca": 20, "ponudba": 1}
        self.begin(list(want), 0, rows=16)
        self.server.stop()
        until(lambda: "ne odgovarja" in self.screen_text(), 25)
        for i in range(3):
            self.press(CTRL, ord("1") + i)
            time.sleep(0.5)
            with self.subTest(tab=i):
                self.assertIn("ne odgovarja", self.screen_text())
        self.server.start()
        for i, (words, rows) in enumerate(want.items()):
            self.press(CTRL, ord("1") + i)
            with self.subTest(tab=words):
                until(lambda: self.rows() == rows, 20, words)

    def test_strange_searches_in_tabs(self):
        """Very long words, a whole path, signs and an empty search as titles: the row stays in order, and after a new start the words are the same."""
        words = ["a" * 3000, self.share + "\\2026\\N26-0003 Peskalni stroj", "&&&", "   ", "\"", "žćčđš 🐦", "zavihki=[[]]", "\\u0000 {} []"]
        self.begin(["x", "y"], 0)
        for x in words:
            self.press(CTRL, ord("T"))
            self.type(x)
            time.sleep(0.3)
            self.ok(x[:20])
        self.good("tabs-strange")
        n = len(self.titles())
        self.close()
        self.start()
        time.sleep(3)
        self.assertEqual(len(self.titles()), n)
        for i, x in list(enumerate(words))[:6]:
            self.press(CTRL, ord("1") + i + 2)
            with self.subTest(words=x[:30]):
                self.assertEqual(self.word(), x[:1999])               # the reader of the harness takes at most 1999 letters


if __name__ == "__main__":
    unittest.main(verbosity=2)
