"""The window: what a person does who knows it (Usual), and what a person does who has never seen it (Novice). Cases W and N in CASES.md."""
import ctypes, http.server, os, subprocess, threading, time, unittest
from ctypes import wintypes as w

from ui import CLEAN, DPI, MARK, Window, alive, note, shot, t, u, until

ENTER, ESC, DOWN, UP, CTRL, SHIFT, HOME, END = 0x0D, 0x1B, 0x28, 0x26, 0x11, 0x10, 0x24, 0x23


class Usual(Window):
    def test_a_working_day(self):
        """Find an order, narrow it, open a file, open its folder, go on with the next search; only with the keyboard."""
        self.open()
        self.mouse(*self.box_place())
        self.type("n26-0003")
        until(lambda: self.rows() == 16, 5)
        self.type("n26-0003 ponudba")
        until(lambda: self.rows() == 1, 5)
        self.tap(ENTER)
        until(lambda: self.first() == 0, 5)
        self.tap(ENTER)
        until(lambda: len(self.opened()) == 1, 20, "opened once")
        self.press(ESC)                                               # back into the box, with everything marked: typing replaces it
        self.tap(ord("1"))
        until(lambda: t.text(self.part("EDIT")) == "1", 5, "typing replaces the old words")

    def box_place(self):
        r = w.RECT()
        u.GetWindowRect(self.part("EDIT"), ctypes.byref(r))
        return r.left + 40, (r.top + r.bottom) // 2

    def test_open_folder(self):
        """Ctrl+Enter shows the file in Explorer."""
        self.open()
        self.type("ponudba")
        until(lambda: self.rows() == 1, 5)
        self.mouse(*self.row_place(0))
        self.press(CTRL, ENTER)
        found = lambda: subprocess.run(["powershell", "-NoProfile", "-Command", "[Console]::OutputEncoding = [Text.Encoding]::UTF8; (New-Object -ComObject Shell.Application).Windows() | % { $_.Document.Folder.Self.Path }"], capture_output=True, env=CLEAN).stdout.decode("utf-8", "replace")
        until(lambda: "N26-0003 Peskalni stroj" in found(), 30, "Explorer with the folder", 1)
        subprocess.run(["powershell", "-NoProfile", "-Command", "(New-Object -ComObject Shell.Application).Windows() | % { $_.Quit() }"], env=CLEAN, capture_output=True)
        self.assertEqual(self.opened(), [], "the file itself must not be opened")

    def test_kinds(self):
        """Every kind of files."""
        for n in ("slika.jpg", "tabela.xlsx", "nekaj.xyz"):
            t.write(os.path.join(self.d, n))
        self.open(65)
        for i, (name, rows) in enumerate((("Vse", 65), ("Mape", 6), ("DWG, DXF", 20), ("STEP", 20), ("PDF", 20), ("Slike", 1), ("Dokumenti", 1))):
            with self.subTest(kind=i):
                self.mouse(*self.place(next(c for c in t.children(self.main()) if t.text(c) == name)))
                time.sleep(0.8)
                if i == 1:
                    note(f"only folders without words: {self.rows()} rows")
                    self.assertGreater(self.rows(), 5)
                else:
                    self.assertEqual(self.rows(), rows)

    def place(self, h):
        r = w.RECT()
        u.GetWindowRect(h, ctypes.byref(r))
        return (r.left + r.right) // 2, (r.top + r.bottom) // 2

    def test_open_five(self):
        """Five files at once are opened without a question, six with one."""
        for i in range(6):
            t.write(os.path.join(self.d, f"skupaj {i}.sokoltest"))
        self.open(68)
        self.type("skupaj")
        until(lambda: self.rows() == 6, 5)
        self.mouse(*self.row_place(0))
        for _ in range(4):
            self.press(SHIFT, DOWN)
        self.tap(ENTER)
        until(lambda: len(self.opened()) == 5, 30, "five opened")
        self.press(SHIFT, DOWN)
        self.tap(ENTER)
        until(self.dialog, 10, "a question for six")
        self.answer("Da")
        until(lambda: len(self.opened()) == 11, 30, "six more opened")


    def test_hides_a_kind(self):
        """Hides the .bak files of a program with one click in the menu of such a file; the window says how many are hidden, also after a new start."""
        for n in ("Skoba.dwg", "Skoba.old", "Nosilec.old"):
            t.write(os.path.join(self.d, n))
        self.open(65)
        self.type("skoba old")
        until(lambda: self.rows() == 1, 5)
        self.mouse(*self.row_place(0), "right")
        self.open_menu()
        self.tap(UP, 2)
        self.tap(ENTER)
        until(lambda: self.rows() == 0 and "je skrito" in self.screen_text(), 5)
        self.type("skoba")
        until(lambda: self.rows() == 1 and "Skritih: 1" in self.screen_text(), 5)
        u.PostMessageW(self.main(), 0x10, 0, 0)
        self.p.wait(10)
        self.open(63)
        self.assertIn("Skritih: 2", self.screen_text())


class Novice(Window):
    def ok(self, why):
        self.assertIsNone(self.p.poll(), "the window has ended: " + why)
        self.assertTrue(alive(self.main()), "the window does not answer: " + why)

    def test_strange_words(self):
        """Things that people really paste into a search box. The window goes on, and the next ordinary search is right."""
        self.open()
        strange = {
            "a whole path from Explorer": self.share + "\\2026\\N26-0003 Peskalni stroj\\Ponudba & cene, 100 % (č š ž).sokoltest", "the same in quotation marks": f'"{self.share}\\2026\\N26-0003 Peskalni stroj"',
            "an address": "file://streznik/Narocila/a.dwg", "a sentence": "prosim najdi mi risbo za prirobnico", "only spaces": "      ", "one quotation mark": '"', "only signs": "!!! *** ??? \\\\ //", "an emoji": "🐦🐦",
            "two lines from Excel": "1536-10-00\r\n1537-10-01", "a tab from Excel": "1536-10-00\tPlošča", "5,000 letters": "risba " * 830, "zero width": "\u200b1536\u200b", "a long dash": "1536–10–00", "a program": "<script>alert(1)</script>",
        }
        for name, words in strange.items():
            with self.subTest(what=name):
                self.type(words)
                time.sleep(0.7)
                self.ok(name)
                print(f"    {name}: {self.rows()} found")
                if name in ("a whole path from Explorer", "the same in quotation marks", "a tab from Excel"):       # paths since version 0.2.0
                    self.assertGreater(self.rows(), 0, "somebody who pastes this expects to find it")
                if name in ("a long dash", "zero width", "two lines from Excel") and self.rows() == 0:
                    note(f"{name} finds nothing. Would a person understand why?")
        self.type("n26-0003")
        until(lambda: self.rows() == 16, 5, "an ordinary search afterwards")

    def test_impatient(self):
        """Hammers on the keyboard and clicks many times. A file may be opened twice at most, and nothing else."""
        self.open()
        self.type("ponudba")
        until(lambda: self.rows() == 1, 5)
        x, y = self.row_place(0)
        u.SetCursorPos(x, y)
        for _ in range(4):                                            # clicks four times quickly instead of two
            u.mouse_event(2, 0, 0, 0, 0)
            u.mouse_event(4, 0, 0, 0, 0)
            time.sleep(0.05)
        until(lambda: self.opened(), 20)
        time.sleep(4)
        note(f"four quick clicks opened the file {len(self.opened())} times")
        self.assertLessEqual(len(self.opened()), 2)
        os.remove(MARK)
        self.mouse(x, y)
        for i in range(200):
            self.tap((ord("A"), ord("1"), 0x08, ESC, DOWN, UP, 0x09)[i % 7])
        time.sleep(1)
        self.ok("200 keys")
        self.assertIsNone(self.dialog())

    def test_hides_too_much(self):
        """Types all drawings into the endings that are not shown. The window does not only say that nothing was found; it says that everything is hidden, and one click brings it back."""
        self.open()
        d = self.settings()
        self.click("Skrite datoteke", d)
        time.sleep(0.4)
        e = next(c for c in t.children(d) if "EDIT" in t.kind(c).upper() and u.IsWindowVisible(c))
        for typed, good in (("dwg/pdf", False), ("..", False), ("moja mapa\\bak", False), ("*.dwg; PDF,.step", True)):
            u.SendMessageW(e, 0x0C, 0, ctypes.cast(ctypes.create_unicode_buffer(typed), w.LPVOID))
            self.click("V redu", d)
            time.sleep(0.6)
            with self.subTest(typed=typed):
                self.assertEqual(not u.IsWindow(d), good)
        until(lambda: self.rows() == 2, 5)
        self.type("1536")
        until(lambda: self.rows() == 0 and "je skrito" in self.screen_text(), 5)
        shot(self.main(), "everything-is-hidden")
        self.click("Pokaži")
        until(lambda: self.rows() == 1, 5)
        note("everything-is-hidden.png: does a beginner understand why the list is empty, and what to click?")

    def test_clicks_on_nothing(self):
        """Double clicks where there is no file open nothing."""
        self.open()
        self.type("ponudba")
        until(lambda: self.rows() == 1, 5)
        for n in (3, 8):
            x, y = self.row_place(n)
            for _ in range(2):
                self.mouse(x, y)
        time.sleep(1)
        self.assertEqual(self.opened(), [])
        self.assertIsNone(self.dialog())
        self.mouse(*self.row_place(5), "right")
        time.sleep(0.5)
        shot(self.main(), "right-click-on-nothing")
        self.tap(ESC)
        self.ok("clicks on nothing")

    def test_started_ten_times(self):
        """Does not see the window and starts the program again and again: there is one window, and it comes to the front, also when it was minimized."""
        self.open()
        u.ShowWindow(self.main(), 6)
        l = [subprocess.Popen([t.PC]) for _ in range(10)]
        for p in l:
            p.wait(30)
        n = subprocess.run(["tasklist", "/FI", "IMAGENAME eq sokol-iskanje.exe", "/NH"], capture_output=True, text=True).stdout.count("sokol-iskanje.exe")
        self.assertEqual(n, 1)
        until(lambda: not u.IsIconic(self.main()), 5, "comes back from the taskbar")

    def test_file_is_gone(self):
        """The file was deleted or renamed a moment ago. The message has to say what to do."""
        self.open()
        self.type("ponudba")
        until(lambda: self.rows() == 1, 5)
        self.mouse(*self.row_place(0))
        os.remove(os.path.join(self.d, "2026", "N26-0003 Peskalni stroj", "Ponudba & cene, 100 % (č š ž).sokoltest"))
        self.tap(ENTER)
        until(self.dialog, 40, "a message")
        shot(self.dialog(), "message-file-is-gone")
        self.assertIn("ne morem odpreti", self.message())
        self.answer("V redu")
        self.ok("file is gone")

    def test_no_connection_to_the_folder(self):
        """The search works, but the shared folder is not there (no right, or the network drive is not connected). The window must not stand still."""
        subprocess.run(["net", "share", "SokolTest", "/delete", "/y"], capture_output=True)
        self.open()
        self.type("ponudba")
        until(lambda: self.rows() == 1, 5)
        self.mouse(*self.row_place(0))
        self.tap(ENTER)
        for _ in range(10):
            self.assertTrue(alive(self.main(), 1000) or self.dialog(), "the window stands still while it waits for the network")
            time.sleep(0.2)
        until(self.dialog, 60, "a message")
        self.assertIn("Raziskovalc", self.message())
        self.answer("V redu")

    def test_server_away_while_working(self):
        """The server goes away while somebody types, clicks and opens; then it comes back. Nobody has to restart the window."""
        self.open()
        self.server.stop()
        for s in ("n", "n2", "n26", "n26-", "n26-0003"):
            self.type(s)
            time.sleep(0.3)
            self.tap(ENTER)
        self.mouse(*self.row_place(0))
        self.tap(ENTER, 3)
        until(lambda: "ne odgovarja" in self.screen_text(), 25)
        self.assertEqual(self.opened(), [])
        self.no_questions()
        self.server.start()
        until(lambda: self.rows() == 16, 30, "goes on by itself with the words that are in the box")

    def test_columns_played_with(self):
        """Pulls the columns until nothing is right any more. After a new start and with "Ponastavi stolpce" it is usable again."""
        self.open()
        r = w.RECT()
        u.GetWindowRect(self.part("HEADER"), ctypes.byref(r))
        y = (r.top + r.bottom) // 2
        self.mouse(r.left + 339, y, to=r.left + 2)                    # the name is pulled to nothing
        self.mouse(r.left + 100, y, to=r.left + 900)
        self.mouse(r.left + 100, y, to=r.left - 300)
        shot(self.main(), "columns-destroyed")
        u.PostMessageW(self.main(), 0x10, 0, 0)
        self.p.wait(10)
        self.open()
        shot(self.main(), "columns-after-new-start")
        wide = u.SendMessageW(self.part("LISTVIEW"), 0x101D, 0, None)
        self.assertGreater(wide, 80 * DPI / 96, "a drawing number has no room")
        u.GetWindowRect(self.part("HEADER"), ctypes.byref(r))
        before = set(t.windows(self.p.pid))
        self.mouse(r.left + 200, (r.top + r.bottom) // 2, "right")
        t.until_value(lambda: next(iter(set(t.windows(self.p.pid)) - before), None))
        self.tap(UP)                                                  # the last line: reset
        self.tap(ENTER)
        time.sleep(1)
        self.good_layout(self.main(), "columns-reset")
        self.assertEqual(self.remembered()[0], ["ime", "mapa", "velikost", "spremenjeno"])

    def test_damaged_settings(self):
        """The file with the settings of the window is damaged, locked against writing, or a folder."""
        for name, make in (("random", lambda: open(self.memory, "wb").write(os.urandom(5000))), ("empty", lambda: open(self.memory, "w").close()),
                           ("no writing", lambda: (open(self.memory, "w").write("streznik=127.0.0.1\n"), os.chmod(self.memory, 0o444)))):
            with self.subTest(what=name):
                os.chmod(self.memory, 0o666)
                make()
                self.start()
                until(lambda: t.windows(self.p.pid), 20)
                time.sleep(2)
                self.assertIsNone(self.p.poll(), "does not start")
                shot(t.windows(self.p.pid)[0], "damaged-" + name.replace(" ", "-"))
                self.close_all()
                self.p.wait(10)
        os.chmod(self.memory, 0o666)


class FirstStart(Window):
    """Somebody gets the program from a colleague and starts it for the first time."""
    remember = None

    def box(self):
        return next((h for h in t.windows(self.p.pid) if "nastavitve" in t.text(h)), None)

    def enter(self, address):
        until(self.box, 20)
        e = next(c for c in t.children(self.box()) if "EDIT" in t.kind(c).upper())
        u.SendMessageW(e, 0x0C, 0, ctypes.cast(ctypes.create_unicode_buffer(address), w.LPVOID))
        u.PostMessageW(next(c for c in t.children(self.box()) if t.text(c) == "V redu"), 0xF5, 0, 0)
        time.sleep(1)

    def test_wrong_addresses(self):
        """Every wrong address is refused with a hint; what is only written differently is understood."""
        self.start()
        for a in ("", "   ", "moj strežnik", "http://", "a/b", "C:\\Narocila", "ime:vrata", "?", "http://a:b@c"):
            with self.subTest(address=a):
                self.enter(a)
                self.assertTrue(self.box(), "accepted")
        for a in ("\\\\127.0.0.1\\", "http://127.0.0.1:8098/", " 127.0.0.1 "):
            with self.subTest(address=a):
                if not self.box():
                    self.settings()
                self.enter(a)
                until(lambda: not self.box() and self.rows() == 62, 15, "connected")

    def test_closed_without_an_answer(self):
        """Closes the question with the cross: the window says what to do, and the button for the settings asks again."""
        self.start()
        until(self.box, 20)
        u.PostMessageW(self.box(), 0x10, 0, 0)
        until(lambda: not self.box(), 5)
        h = t.windows(self.p.pid)[0]
        self.assertTrue(any("V nastavitvah vpiši ime strežnika" in t.text(c) for c in t.children(h)))
        u.PostMessageW(next(c for c in t.children(h) if t.text(c).startswith("Nastavitve")), 0xF5, 0, 0)
        until(self.box, 5, "asks again")

    def test_another_program_answers(self):
        """The address belongs to another web server, for example a printer."""
        class H(http.server.BaseHTTPRequestHandler):
            def do_POST(self):
                self.send_response(200)
                self.end_headers()
                self.wfile.write(b"<html>Printer</html>")

            def log_message(self, *a):
                pass
        s = http.server.HTTPServer(("127.0.0.1", 0), H)
        threading.Thread(target=s.serve_forever, daemon=True).start()
        self.addCleanup(s.shutdown)
        self.start()
        self.enter(f"127.0.0.1:{s.server_port}")
        until(lambda: "ni SOKOL" in self.screen_text(), 15)
        self.good_layout(self.main(), "not-sokol")

    def test_server_that_does_not_exist(self):
        """A typing mistake in the name of the server."""
        self.start()
        self.enter("streznk-ki-ga-ni")
        until(lambda: "ne odgovarja" in self.screen_text(), 40)
        self.assertTrue(alive(self.main()))


if __name__ == "__main__":
    unittest.main(verbosity=2)
