"""What the tests share: what the list has to be (worked out here once more, independently of the program), and small tools."""
import ctypes, json, os, shutil, stat, subprocess, sys, tempfile, time
from datetime import datetime, timedelta, timezone

WINDOWS = os.name == "nt"
HERE = os.path.dirname(os.path.abspath(__file__))
EXE = os.environ.get("SRAKA_EXE") or os.path.join(HERE, "..", "out", "sraka.exe")
CAD, PAPER = {".dwg", ".dxf", ".step", ".stp"}, {".pdf", ".png", ".jpg", ".jpeg", ".tif", ".tiff"}


def raw(p):
    return "\\\\?\\" + p if WINDOWS and not p.startswith("\\\\?\\") else p


def expected(folder, inside=("risbe",)):
    """the right list: {path: (size, time)}"""
    out = {}

    def go(d, rel, paper):
        with os.scandir(d) as it:
            for e in it:
                s = e.stat(follow_symlinks=False)
                a = getattr(s, "st_file_attributes", 0)
                tag = getattr(s, "st_reparse_tag", 0)
                if e.name[0] in "~." or e.name.lower() in ("$recycle.bin", "system volume information") or a & 6 or e.is_symlink() or a & 0x400 and tag & 0x20000000:
                    continue
                p = f"{rel}/{e.name}" if rel else e.name
                if stat.S_ISDIR(s.st_mode) or a & 0x10:
                    try:
                        go(e.path, p, paper or e.name.lower() in inside)
                    except PermissionError:
                        pass
                    continue
                ext = os.path.splitext(e.name)[1].lower()
                if ext in CAD or paper and ext in PAPER:
                    # whole seconds, always rounded down (floats would now and then round up)
                    out[p] = (s.st_size, (datetime(1970, 1, 1, tzinfo=timezone.utc) + timedelta(seconds=s.st_mtime_ns // 10**9)).strftime("%Y-%m-%dT%H:%M:%SZ"))

    go(raw(folder), "", any(x.lower() in inside for x in folder.replace("\\", "/").split("/")))
    return out


def write(path, text="x"):
    os.makedirs(os.path.dirname(raw(path)), exist_ok=True)
    with open(raw(path), "w") as f:
        f.write(text)


def until(what, seconds, why="", step=0.05):
    """waits until what() is true and returns how long it took"""
    t = time.time()
    while True:
        try:
            if what():
                return time.time() - t
        except (KeyError, FileNotFoundError):
            pass
        if time.time() - t > seconds:
            raise AssertionError(f"not in {seconds} s: {why}")
        time.sleep(step)


def difference(sova, folder, root="narocila"):
    a, b = expected(folder), sova.files(root) or {}
    return {"missing": [k for k in a if k not in b][:5], "too many": [k for k in b if k not in a][:5], "different": [(k, a[k], b[k]) for k in a if k in b and a[k] != b[k]][:5], "should": len(a), "is": len(b)}


def same(sova, folder, seconds, root="narocila"):
    """waits until the list in SOVA is the same as the folder"""
    t, last = time.time(), None
    while time.time() - t < seconds:
        try:
            if sova.files(root) == expected(folder):
                return time.time() - t
        except FileNotFoundError:
            pass
        time.sleep(0.1)
    raise AssertionError(f"not the same after {seconds} s: {difference(sova, folder, root)}")


class Sraka:
    """the program without a service, with its settings in a folder of its own"""

    def __init__(self, folder, url, key="sova_test", quick=1, night="02:00", inside=("RISBE",), roots=None, start=True):
        self.dir = tempfile.mkdtemp(prefix="sraka-data-")
        with open(os.path.join(self.dir, "settings.json"), "w", encoding="utf-8") as f:
            json.dump({"url": url, "key": "", "inside": list(inside), "night": night, "folders": [{"name": n, "path": p} for n, p in (roots or {"narocila": folder}).items()]}, f)
        self.env = {**os.environ, "SRAKA_KEY": key, "SRAKA_QUICK": str(quick)}
        self.p = None
        if start:
            self.start()

    def start(self):
        self.p = subprocess.Popen([EXE, "console", self.dir], env=self.env, stdout=subprocess.DEVNULL, stderr=subprocess.STDOUT)

    def stop(self):
        if self.p:
            self.p.kill()
            self.p.wait()
            self.p = None

    def log(self):
        d, t = os.path.join(self.dir, "log"), ""
        for n in sorted(os.listdir(d)) if os.path.isdir(d) else []:
            if n.endswith(".log"):
                with open(os.path.join(d, n), encoding="utf-8") as f:
                    t += f.read()
        return t

    def status(self):
        for _ in range(20):
            try:
                with open(os.path.join(self.dir, "log", "status.json"), encoding="utf-8") as f:
                    return json.load(f)
            except (OSError, ValueError):
                time.sleep(0.1)
        return None


def remove(folder):
    def again(f, p, e):
        os.chmod(p, stat.S_IWRITE)
        f(p)
    shutil.rmtree(raw(folder), onexc=again)
