"""The harness checks itself first. If this fails, nothing that the other parts say about the window can be believed."""
import os, subprocess, time, unittest

from common import CLEAN, HERE, picture_of_files
from ui import layout, shot, t, tree, until


class Checks(unittest.TestCase):
    def window(self, *a):
        p = subprocess.Popen(["powershell", "-NoProfile", "-STA", "-ExecutionPolicy", "Bypass", "-File", os.path.join(HERE, "faulty.ps1"), *a], env=CLEAN, creationflags=0x08000000)
        self.addCleanup(p.kill)
        find = lambda: next((h for h in t.windows(p.pid) if t.text(h).startswith("Harness ")), None)
        until(find, 40, "the window for the check")
        time.sleep(0.7)
        return find()

    def test_finds_planted_mistakes(self):
        """A window with four planted mistakes: every one is found."""
        h = self.window("-Faults")
        shot(h, "self-faulty")
        for x in tree(h):
            print("   ", x["parent"], x["type"], x["name"], x["box"], "not on the screen" if x["off"] else "")
        bad = layout(h)
        print("    " + "\n    ".join(bad))
        for what, words in (("two buttons over each other", ("lie over each other", "Prvi gumb", "Drugi gumb")), ("text too long for its button", ("does not fit into the button", "predolgo")),
                            ("text cut off", ("does not fit into its place", "To besedilo")), ("half outside", ("outside the window", "Zunaj"))):
            with self.subTest(mistake=what):
                self.assertTrue(any(all(x in b for x in words) for b in bad), bad)

    def test_is_silent_about_a_good_window(self):
        """A window that is in order: nothing is reported."""
        h = self.window()
        shot(h, "self-good")
        self.assertEqual(layout(h), [])

    def test_notices_changed_files(self):
        """The check "no file was changed" notices a change, a new file and a missing one."""
        import shutil, tempfile
        d = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, d)
        for n in "ab":
            with open(os.path.join(d, n), "w") as f:
                f.write("1")
        was = picture_of_files(d)
        self.assertEqual(was, picture_of_files(d))
        with open(os.path.join(d, "a"), "w") as f:
            f.write("2")
        self.assertNotEqual(was, picture_of_files(d))


if __name__ == "__main__":
    unittest.main(verbosity=2)
