"""What all parts of the harness share, also those without a window. Only standard Python (3.12 or newer)."""
import hashlib, os, re, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "tests"))
from helper import EXE, Admin, Sokol, ask, expected, free_port, raw, remove, same, until, write      # noqa: F401  (for the others)

WINDOWS = os.name == "nt"
OUT = os.environ.get("HARNESS_OUT") or os.path.join(HERE, "out")
CLEAN = {k: v for k, v in os.environ.items() if k.upper() != "PSMODULEPATH"}


def note(text):
    """something that is not right or wrong by itself, but that the testing agent has to judge"""
    print("NOTE: " + " ".join(str(text).split()), flush=True)


def show(text):
    print("    | " + text.strip().replace("\r", "").replace("\n", "\n    | "), flush=True)


def cmd(*a, ok=True, timeout=120):
    r = subprocess.run(a, capture_output=True, stdin=subprocess.DEVNULL, timeout=timeout, env=CLEAN)
    t = r.stdout.decode("utf-8", "replace") + r.stderr.decode("utf-8", "replace")
    if ok and r.returncode:
        raise AssertionError(f"{a} -> {r.returncode}: {t}")
    return t


def powershell(what, **k):
    return cmd("powershell", "-NoProfile", "-STA", "-Command", "[Console]::OutputEncoding = [Text.Encoding]::UTF8; " + what, **k)


def picture_of_files(folder):
    """names, sizes, times and content of all files: to prove that nothing was changed"""
    out = {}
    for d, k, f in os.walk(raw(folder)):
        for n in f:
            p = os.path.join(d, n)
            try:
                s = os.stat(p)
                h = hashlib.sha256()
                with open(p, "rb") as x:
                    h.update(x.read(1 << 20))
                out[p] = (s.st_size, s.st_mtime_ns, h.hexdigest())
            except OSError as e:
                out[p] = type(e).__name__
        for n in k:
            out[os.path.join(d, n)] = "folder"
    return out


CRASH = re.compile(r"Unhandled|Exception|^\s+at \w+\.|NullReference|System\.[A-Z]", re.M)


def understandable(case, text):
    """no message may look like a crash of the program: a person cannot do anything with that"""
    case.assertIsNone(CRASH.search(text), "looks like a crash, not like a message for a person: " + text[-1500:])


def orders(folder, count=5):
    """a made-up folder with orders, as the owner has them"""
    names = ["Plošča", "Nosilec", "Žleb", "Prirobnica", "Čep", "Ohišje"]
    n = 0
    for o in range(count):
        q = os.path.join(folder, "2026", f"N26-{o + 1:04d} Peskalni stroj")
        for x in range(6):
            no = f"{1600 + o}-10-{x + 1:02d} {names[x]}"
            write(os.path.join(q, "RISBE", no + ".dwg"), "x" * (n + 1))
            write(os.path.join(q, "RISBE", "PDF", no + ".pdf"), "x")
            n += 2
        write(os.path.join(q, "Ponudba kupcu.docx"))
        write(os.path.join(q, "Cene.xlsx"))
        n += 2
    return n
