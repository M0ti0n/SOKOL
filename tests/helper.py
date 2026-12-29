"""What the tests share: what the list has to be (worked out here once more, independently of the program), and small tools."""
import json, os, shutil, socket, ssl, stat, subprocess, tempfile, time, urllib.error, urllib.request
from datetime import datetime, timedelta, timezone

WINDOWS = os.name == "nt"
HERE = os.path.dirname(os.path.abspath(__file__))
EXE = os.environ.get("SOKOL_EXE") or os.path.join(HERE, "..", "out", "sokol.exe")
CAD, PAPER = {".dwg", ".dxf", ".step", ".stp"}, {".pdf", ".png", ".jpg", ".jpeg", ".tif", ".tiff"}


HOME = None if WINDOWS else os.path.expanduser("~")          # on Linux /tmp belongs to the system, and nothing in it can be chosen
OPENER = urllib.request.build_opener(urllib.request.ProxyHandler({}))


def raw(p):
    return "\\\\?\\" + p if WINDOWS and not p.startswith("\\\\?\\") else p


def expected(folder, inside=("risbe",), all=False):
    """the right list: {path: (size, time)}. all: every file, as for the search"""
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
                if all or ext in CAD or paper and ext in PAPER:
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
        except (KeyError, FileNotFoundError, StopIteration):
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


class Sokol:
    """the program without a service, with its settings in a folder of its own"""

    def __init__(self, folder, url, key="sova_test", quick=1, night="02:00", inside=("RISBE",), roots=None, start=True, port=0, shares=None):
        self.dir = tempfile.mkdtemp(prefix="sokol-data-")
        with open(os.path.join(self.dir, "settings.json"), "w", encoding="utf-8") as f:
            json.dump({"url": url, "key": "", "port": port, "inside": list(inside), "night": night, "folders": [{"name": n, "path": p, "share": (shares or {}).get(n, "")} for n, p in (roots or {"narocila": folder}).items()]}, f)
        self.env = {**os.environ, "SOKOL_KEY": key, "SOKOL_QUICK": str(quick)}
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


def ask(port, path, body, headers=None, method="POST"):
    """(status, answer) from the search"""
    b = body if isinstance(body, bytes) else json.dumps(body, ensure_ascii=False).encode()
    r = urllib.request.Request(f"http://127.0.0.1:{port}{path}", b if method != "GET" else None, {"Content-Type": "application/json", **(headers or {})}, method=method)
    try:
        with OPENER.open(r, timeout=30) as a:
            t = a.read()
            return a.status, json.loads(t) if t and "json" in a.headers["Content-Type"] else None
    except urllib.error.HTTPError as e:
        t = e.read()
        e.close()
        return e.code, json.loads(t) if t[:1] == b"{" else None


def secure(url, ca, body=None, headers=None):
    """(status, text) over https, trusting only this certificate authority"""
    c = ssl.create_default_context(cadata=ca)
    r = urllib.request.Request(url, None if body is None else json.dumps(body).encode(), {"Content-Type": "application/json", **(headers or {})})
    try:
        with urllib.request.build_opener(urllib.request.ProxyHandler({}), urllib.request.HTTPSHandler(context=c)).open(r, timeout=20) as a:
            return a.status, a.read().decode()
    except urllib.error.HTTPError as e:
        t = e.read().decode()
        e.close()
        return e.code, t


def free_port():
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def remove(folder):
    def again(f, p, e):
        os.chmod(p, stat.S_IWRITE)
        f(p)
    shutil.rmtree(raw(folder), onexc=again)


class Admin:
    """the settings of the server, asked as the page asks for them"""

    def __init__(self, port):
        self.port, self.session = port, ""

    def raw(self, do, headers=None, **more):
        return ask(self.port, "/api/admin", {"do": do, **more}, headers={"X-Sokol-Session": self.session, **(headers or {})})

    def __call__(self, do, **more):
        code, a = self.raw(do, **more)
        assert code == 200, (do, code, a)
        return a

    def begin(self, code, password="skrivnost"):
        self.session = self("begin", code=code, password=password)["session"]
        return self

    def enter(self, password="skrivnost"):
        self.session = self("enter", password=password)["session"]
        return self

    def save(self, folders=None, **change):
        """what is chosen now, with some of it changed"""
        now = self("get")
        have = {x["path"]: x for x in now["folders"]}
        new = {"url": now["url"], "key": "", "night": now["night"], "inside": now["inside"], "folders": now["folders"], **change}
        if folders is not None:
            new["folders"] = [{"path": f, "share": self("look", path=f)["share"], **({"name": have[f]["name"], "share": have[f]["share"]} if f in have else {})} if isinstance(f, str) else f for f in folders]
        return self("save", **new)
