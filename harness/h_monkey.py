"""A person without any plan: presses, clicks, drags and types at random for some minutes. Case M in CASES.md. HARNESS_SEED repeats the same person, HARNESS_MINUTES says how long."""
import ctypes, os, random, time, unittest
from ctypes import wintypes as w

from common import picture_of_files
from ui import Window, alive, layout, note, shot, t, u, until

SEED = int(os.environ.get("HARNESS_SEED") or random.randrange(10**6))
MINUTES = float(os.environ.get("HARNESS_MINUTES") or 3)


class Monkey(Window):
    def test_random_person(self):
        """The window goes on living and answering, its layout stays in order, only files that are on the list are opened, and no file on the server is changed."""
        r = random.Random(SEED)
        print(f"    HARNESS_SEED={SEED} HARNESS_MINUTES={MINUTES}")
        self.open()
        was = picture_of_files(self.d)
        safe = [0x08, 0x09, 0x0D, 0x1B, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x70 + 1, 0x70 + 4, *range(0x30, 0x3A), *range(0x41, 0x5B), 0xBE, 0xBD]     # no Windows key, no F4, no Alt
        words = ["n26", "plosca", "*.dwg", "ponudba", "!", "\"", "1536-10-00", "žleb", "a" * 300, "\\\\", ""]
        end, steps, looks, last = time.time() + MINUTES * 60, 0, 0, []
        area = w.RECT()

        def say(what):
            last.append(what)
            del last[:-15]

        while time.time() < end:
            steps += 1
            self.assertIsNone(self.p.poll(), f"the window has ended. The last steps: {last}")
            self.assertIsNone(self.broken(), f"the program has crashed. The last steps: {last}")
            for h in t.windows(self.p.pid):                           # questions and the settings are closed again, sometimes with yes
                if h == self.dialog():
                    buttons = [c for c in t.children(h) if t.text(c) in ("Da", "Ne", "V redu")]
                    u.PostMessageW(r.choice(buttons), 0xF5, 0, 0)
                elif "nastavitve" in t.text(h) and r.random() < 0.3:
                    u.PostMessageW(h, 0x10, 0, 0)
            try:
                m = self.main()
            except StopIteration:
                time.sleep(0.2)
                continue
            u.GetWindowRect(m, ctypes.byref(area))
            x, y = r.randrange(area.left + 12, max(area.left + 13, area.right - 12)), r.randrange(area.top + 56, max(area.top + 57, area.bottom - 8))
            what = r.random()
            if u.GetForegroundWindow() not in t.windows(self.p.pid) and what < 0.7:
                self.mouse(area.left + 60, area.top + 80)             # never type into another program
                continue
            if what < 0.35:
                k = r.choice(safe)
                say(f"key {k:#x}")
                self.tap(k, r.choice((1, 1, 1, 5)))
            elif what < 0.45:
                k = r.choice((ord("A"), ord("C"), ord("V"), ord("X"), ord("Z"), ord("F"), 0x24, 0x23, ord("T"), ord("T"), ord("W"), 0x09, 0x09, ord("1"), ord("3"), ord("9")))
                say(f"Ctrl+{k:#x}")
                self.press(0x11, k)
            elif what < 0.55:
                s = r.choice(words)
                say(f"types {s[:20]}")
                self.type(s)
            elif what < 0.62 and self.has_tabs():                     # in the row of tabs, but not on the three buttons of the window
                y = area.top + r.randrange(12, 44)
                if self.hit(x, y) in (1, 2):
                    to = r.choice((None, None, None, r.randrange(area.left + 12, max(area.left + 13, area.right - 12))))
                    say(f"tabs {x - area.left} -> {to and to - area.left}")
                    button = r.choice(("", "", "", "right")) if to is None else ""
                    title = self.hit(x, y) == 2
                    self.mouse(x, y, button, to=to)
                    if button and title:                              # the menu of Windows: its last line closes the window, and the next click could hit it
                        self.tap(0x1B)
            elif what < 0.75:
                say(f"click {x - area.left},{y - area.top}")
                self.mouse(x, y, r.choice(("", "", "right")))
            elif what < 0.85:
                to = r.randrange(area.left + 12, max(area.left + 13, area.right - 12))
                say(f"drags {x - area.left} -> {to - area.left} at {y - area.top}")
                self.mouse(x, y, to=to)
            elif what < 0.93:
                a, b = r.randrange(300, 1300), r.randrange(200, 800)
                say(f"size {a}x{b}")
                self.size(a, b)
            else:
                k = r.choice((3, 9, 6, 9))
                say(f"show {k}")
                u.ShowWindow(m, k)
                time.sleep(0.3)
                u.ShowWindow(m, 9)
            if steps % 40 == 0:
                self.no_questions()
                self.assertTrue(alive(m, 5000) or self.dialog(), f"the window does not answer. The last steps: {last}")
                self.tap(0x1B, 3)
                time.sleep(0.4)
                if not self.dialog() and not u.IsIconic(m):
                    bad = layout(m, headers=False) + self.tab_mistakes()
                    looks += 1
                    if bad:
                        shot(m, f"monkey-{steps}")
                    self.assertEqual(bad, [], f"the layout is broken. The last steps: {last}")
        print(f"    {steps} steps, {looks} looks at the layout, {len(self.opened())} files opened")
        self.assertEqual(was, picture_of_files(self.d), "files on the server were changed")
        for f in self.opened():
            self.assertTrue(f.lower().startswith(self.share.lower()), f)
        self.close_all()
        self.p.wait(10)
        self.start()                                                  # not open(): the tabs of the random person come back, so the list can be any
        time.sleep(4)
        self.assertTrue(alive(self.main()), "does not start any more")
        self.assertEqual(self.tab_mistakes(), [])
        note("after the random person the window starts again; see monkey-afterwards.png")
        shot(self.main(), "monkey-afterwards")


if __name__ == "__main__":
    unittest.main(verbosity=2)
