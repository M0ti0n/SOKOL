"""Runs the harness and writes a report. Read AGENT.md first.

    python harness/run.py --test-computer --release v0.3.0
    python harness/run.py --test-computer --release v0.3.0 --only h_ui.Layout.test_menus
    python harness/run.py --list
"""
import argparse, ast, contextlib, datetime, glob, hashlib, json, os, platform, random, re, shutil, subprocess, sys, threading, time, unittest, urllib.request, zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
TESTS = os.path.join(HERE, "..", "tests")
# name: (modules, minutes that it may take at most, what it is)
PARTS = {
    "self": (["h_self"], 5, "the harness checks itself; always first"),
    "ui": (["h_ui"], 30, "positions, overlaps, texts that do not fit, menus, bigger letters"),
    "window": (["h_window"], 30, "the window: usual use and beginners"),
    "tabs": (["h_tabs"], 40, "tabs and the title bar: places, colors, usual use and beginners"),
    "monkey": (["h_monkey"], 20, "the window: a random person"),
    "server": (["h_server"], 40, "searching, work with files, other apps, AI, SOVA, endurance"),
    "commands": (["h_commands"], 60, "check, setup, status, uninstall; INSTALLS AND REMOVES THE SERVICE"),
    "ordinary": (["test_search", "test_pc", "test_service", "test_list"], 60, "the tests of the developers, once more"),
}


def cases(module):
    """[(id, first lines of its description)] without importing it (that needs Windows)"""
    p = os.path.join(HERE if module.startswith("h_") else TESTS, module + ".py")
    with open(p, encoding="utf-8") as f:
        tree = ast.parse(f.read())
    return [(f"{module}.{c.name}.{m.name}", " ".join((ast.get_docstring(m) or "").split())) for c in tree.body if isinstance(c, ast.ClassDef) for m in c.body if isinstance(m, ast.FunctionDef) and m.name.startswith("test")]


# ---- inside: one module in a process of its own -----------------------------------------------------------------------
class Tell(unittest.TestResult):
    def say(self, **k):
        sys.stderr.flush()
        print("@@" + json.dumps(k, ensure_ascii=False), flush=True)

    def startTest(self, test):
        super().startTest(test)
        self.bad, self.time = [], time.time()
        self.say(start=test.id())

    def add(self, test, err, sub=None):
        kind = "FAIL" if issubclass(err[0], AssertionError) else "ERROR"
        self.bad.append({"kind": kind, "at": str(sub), "text": self._exc_info_to_string(err, test)} if sub else {"kind": kind, "text": self._exc_info_to_string(err, test)})

    def addFailure(self, test, err):
        super().addFailure(test, err)
        self.add(test, err)

    def addError(self, test, err):
        super().addError(test, err)
        if hasattr(test, "_testMethodName"):
            self.add(test, err)
        else:                                      # before the first case of a class
            self.say(end=str(test), result="ERROR", bad=[{"kind": "ERROR", "text": self._exc_info_to_string(err, test)}], seconds=0)

    def addSubTest(self, test, sub, err):
        super().addSubTest(test, sub, err)
        if err:
            self.add(test, err, sub._subDescription() if hasattr(sub, "_subDescription") else sub)

    def addSkip(self, test, reason):
        super().addSkip(test, reason)
        if hasattr(test, "_testMethodName"):
            self.skip = reason
        else:
            self.say(end=str(test), result="NOT RUN", why=reason, bad=[], seconds=0)

    def stopTest(self, test):
        super().stopTest(test)
        why, self.skip = getattr(self, "skip", None), None
        self.say(end=test.id(), result="ERROR" if any(b["kind"] == "ERROR" for b in self.bad) else "FAIL" if self.bad else "NOT RUN" if why else "PASS", why=why, bad=self.bad, seconds=round(time.time() - self.time, 1))


def inside(module, only):
    sys.path[:0] = [HERE, TESTS]
    names = [only] if only else [module]
    unittest.defaultTestLoader.loadTestsFromNames(names).run(Tell())


def short(text):
    """a traceback without what does not help: only the places in the harness, and the message"""
    text = text.strip().split("During handling of the above exception, another exception occurred:")[-1].strip()
    l, keep = text.splitlines(), []
    at = max((i for i, x in enumerate(l) if x.startswith('  File "')), default=-1)
    for i, x in enumerate(l[:at + 1]):
        m = re.match(r'  File "(.*)", line (\d+), in (\w+)', x)
        if m and os.path.basename(os.path.dirname(m[1].replace("\\", "/"))) in ("harness", "tests"):
            keep.append(f"{os.path.basename(m[1].replace(chr(92), '/'))}:{m[2]} {m[3]}: {l[i + 1].strip() if i + 1 < len(l) else ''}")
    rest = [x for x in l[at + 1:] if x.strip(" ~^")]
    return "\n".join(keep + rest[1:] if at >= 0 else rest)


# ---- outside ----------------------------------------------------------------------------------------------------------
def stop(text):
    print(text)
    sys.exit(2)


def get(release):
    """the published programs, compared with their published SHA-256"""
    d = os.path.join(HERE, "out", "programs-" + re.sub(r"[^\w.-]", "", release))
    os.makedirs(d, exist_ok=True)
    z = os.path.join(d, "sokol.zip")
    if not os.path.exists(z):
        print(f"downloading {release} ...", flush=True)
        urllib.request.urlretrieve(f"https://github.com/M0ti0n/SOKOL/releases/download/{release}/sokol.zip", z + ".part")
        os.replace(z + ".part", z)
    with zipfile.ZipFile(z) as f:
        f.extractall(d)
    for n in ("sokol.exe", "sokol-iskanje.exe"):
        with open(os.path.join(d, n), "rb") as f, open(os.path.join(d, n + ".sha256"), encoding="utf-8-sig") as g:
            if hashlib.sha256(f.read()).hexdigest().upper() != g.read().split()[0].upper():
                stop(f"The SHA-256 of {n} is not the published one. Do not run it.")
    return os.path.join(d, "sokol.exe"), os.path.join(d, "sokol-iskanje.exe")


def safe():
    if os.name != "nt":
        stop("The harness needs Windows. Without one, use the workflow 'harness' in GitHub Actions (see AGENT.md).")
    if sys.version_info < (3, 12):
        stop("Python 3.12 or newer is needed.")
    if subprocess.run(["sc.exe", "query", "Sokol"], capture_output=True).returncode == 0 or os.path.exists(r"C:\ProgramData\Sokol"):
        stop("SOKOL is installed on this computer. The harness would remove it, so it stops here. Use another computer, one that is only for testing.")
    if subprocess.run(["tasklist", "/FI", "IMAGENAME eq sokol-iskanje.exe", "/NH"], capture_output=True, text=True).stdout.count("sokol-iskanje.exe"):
        stop("The SOKOL window is open. Close it first: the harness would type into it.")


def run(module, only, env, minutes, log, results):
    for f in glob.glob(r"C:\Windows\Temp\sokol-*"):                     # one is left by every uninstall from the installed copy, until Windows starts again; a case counts them
        with contextlib.suppress(OSError):
            os.remove(f)
    p = subprocess.Popen([sys.executable, "-X", "utf8", "-u", "-W", "ignore::ResourceWarning", os.path.abspath(__file__), "--inside", module, *(["--only", only] if only else [])], env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding="utf-8", errors="replace")
    now, late = {"id": module, "lines": []}, []

    def kill():
        late.append(1)
        subprocess.run(["taskkill", "/F", "/T", "/PID", str(p.pid)], capture_output=True)
    clock = threading.Timer(minutes * 60, kill)
    clock.start()
    for line in p.stdout:
        line = line.rstrip()
        if line.startswith("<<PNG"):
            print(line, flush=True)                # pictures for the log on GitHub; not into the report
            continue
        log.write(line + "\n")
        log.flush()
        if not line.startswith("@@"):
            now["lines"].append(line)
            print(line, flush=True)
            continue
        m = json.loads(line[2:])
        if "start" in m:
            now = {"id": m["start"].removeprefix("__main__."), "lines": []}
            print(f"\n=== {now['id']}", flush=True)
        else:
            i = m["end"] if now["id"] == module else now["id"]
            results.append({"id": i, "result": m["result"], "seconds": m["seconds"], "why": m.get("why"), "bad": m["bad"], "lines": now["lines"]})
            print(f"--- {m['result']} ({m['seconds']} s) {m.get('why') or ''}", flush=True)
            for b in m["bad"]:
                b["text"] = short(b["text"])
                print("    " + b.get("at", "") + " " + next((x for x in b["text"].splitlines() if "Error" in x), b["text"][-300:])[:300], flush=True)
            now = {"id": module, "lines": []}
    p.wait()
    clock.cancel()
    if late or p.returncode:
        done = {r["id"] for r in results}
        why = f"stopped after {minutes} minutes" if late else f"the process ended with {p.returncode}"
        if now["id"] != module:
            results.append({"id": now["id"], "result": "ERROR", "seconds": 0, "why": why, "bad": [{"kind": "ERROR", "text": why + "\n" + "\n".join(now["lines"][-20:])}], "lines": now["lines"]})
            done.add(now["id"])
        for i, _ in cases(module):
            if i not in done and (not only or i.startswith(only)):
                results.append({"id": i, "result": "NOT RUN", "seconds": 0, "why": why, "bad": [], "lines": []})


def report(out, results, facts):
    about = {i: d for part in PARTS.values() for m in part[0] for i, d in cases(m)}
    count = {k: sum(r["result"] == k for r in results) for k in ("PASS", "FAIL", "ERROR", "NOT RUN")}
    l = ["# SOKOL: report of the harness", "", "Written by `harness/run.py`. The testing agent copies the facts from here into its own report (`REPORT.md`) and judges them.", "", "| | |", "|---|---|"]
    l += [f"| {k} | {v} |" for k, v in facts.items()]
    l += ["", "| PASS | FAIL | ERROR | NOT RUN |", "|---|---|---|---|", f"| {count['PASS']} | {count['FAIL']} | {count['ERROR']} | {count['NOT RUN']} |", ""]
    if any(r["id"].startswith("h_self") and r["result"] != "PASS" for r in results):
        l += ["**The self-check of the harness did not pass. Do not believe what the parts `ui`, `window` and `monkey` say before that is understood.**", ""]
    l += ["FAIL: SOKOL did something else than expected. ERROR: the case itself broke off; look whether SOKOL or the harness is the reason. NOT RUN: not tested, never write that it works.", ""]
    for title, kinds in (("Failed", ("FAIL", "ERROR")), ("Not run", ("NOT RUN",))):
        those = [r for r in results if r["result"] in kinds]
        l += [f"## {title}: {len(those)}", ""]
        for r in those:
            l += [f"### {r['result']} `{r['id']}`", "", about.get(r["id"], ""), ""]
            if r["why"]:
                l += [f"Why: {r['why']}", ""]
            for b in r["bad"]:
                l += [f"**At {b['at']}**" if b.get("at") else "", "", "```", b["text"][-2500:], "```", ""]
            if kinds[0] == "FAIL":
                l += ["What it printed:", "", "```", "\n".join(r["lines"][-25:])[-3000:], "```", "", "Again:", "", "```", f"python harness/run.py --test-computer {facts['how']} --only {r['id']}", "```", ""]
    if results and all(r["result"] == "NOT RUN" for r in results):
        l += ["**Nothing was tested.**", ""]
    l += ["## To judge", "", "The harness cannot decide these. Look at each one and at the pictures.", ""]
    l += [f"- `{r['id']}`: {x[6:]}" for r in results for x in r["lines"] if x.startswith("NOTE: ")]
    l += ["", "## Passed", "", "| Case | Seconds | What |", "|---|---|---|"] + [f"| `{r['id']}` | {r['seconds']} | {about.get(r['id'], '')} |" for r in results if r["result"] == "PASS"]
    with open(os.path.join(out, "report.md"), "w", encoding="utf-8") as f:
        f.write("\n".join(l) + "\n")
    with open(os.path.join(out, "report.json"), "w", encoding="utf-8") as f:
        json.dump({"facts": facts, "count": count, "results": results}, f, ensure_ascii=False, indent=1)
    return count


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("--test-computer", action="store_true", help="yes, this computer is only for testing: SOKOL may be installed and removed, keyboard and mouse are used")
    a.add_argument("--release", help="download this published version, for example v0.3.0")
    a.add_argument("--sokol", help="or: path of sokol.exe")
    a.add_argument("--window", help="and the path of sokol-iskanje.exe")
    a.add_argument("--parts", default=",".join(PARTS), help="only these parts, with commas: " + ", ".join(PARTS))
    a.add_argument("--only", help="only one case or class, for example h_ui.Layout or h_ui.Layout.test_menus")
    a.add_argument("--minutes", type=float, default=3, help="how long the random parts take")
    a.add_argument("--seed", type=int, help="repeats the random parts exactly")
    a.add_argument("--out", help="folder for the report")
    a.add_argument("--list", action="store_true", help="only show all cases")
    a.add_argument("--check", action="store_true", help="only check that CASES.md names every case")
    a.add_argument("--inside", help=argparse.SUPPRESS)
    o = a.parse_args()
    if o.inside:
        return inside(o.inside, o.only)
    if o.list:
        for name, (modules, _, what) in PARTS.items():
            print(f"\n{name}: {what}")
            for m in modules:
                for i, d in cases(m):
                    print(f"  {i}\n      {d}")
        return
    if o.check:
        with open(os.path.join(HERE, "CASES.md"), encoding="utf-8") as f:
            text = f.read()
        known = {i for modules, _, _ in PARTS.values() for m in modules if m.startswith("h_") for i, _ in cases(m)}
        named = set(re.findall(r"`(h_\w+\.\w+\.test_\w+)`", text))
        if known != named:
            stop(f"not in CASES.md: {sorted(known - named)}\nin CASES.md, but there is no such case: {sorted(named - known)}")
        print(f"CASES.md names all {len(known)} cases.")
        return
    if not o.test_computer:
        stop("This installs and removes SOKOL and uses keyboard and mouse. Run it only on a computer that is meant for testing, and say so with --test-computer.")
    safe()
    if o.release:
        exe, pc = get(o.release)
        how = "--release " + o.release
    elif o.sokol and o.window:
        exe, pc = os.path.abspath(o.sokol), os.path.abspath(o.window)
        how = f'--sokol "{exe}" --window "{pc}"'
    else:
        stop("Say which programs to test: --release v0.3.0, or --sokol and --window with their paths.")
    out = os.path.abspath(o.out or os.path.join(HERE, "out", datetime.datetime.now().strftime("%Y-%m-%d_%H-%M-%S")))
    os.makedirs(out, exist_ok=True)
    seed = o.seed if o.seed is not None else random.randrange(10**6)
    env = {**os.environ, "SOKOL_EXE": exe, "SOKOL_PC": pc, "HARNESS_OUT": out, "HARNESS_SEED": str(seed), "SOKOL_SEED": str(seed), "HARNESS_MINUTES": str(o.minutes), "SOKOL_MINUTES": str(o.minutes), "PYTHONUTF8": "1"}
    sha = lambda p: hashlib.sha256(open(p, "rb").read()).hexdigest().upper()
    facts = {"date": datetime.datetime.now().strftime("%Y-%m-%d %H:%M"), "sokol.exe": sha(exe), "sokol-iskanje.exe": sha(pc), "Windows": platform.platform(), "seed": seed, "minutes for the random parts": o.minutes, "how": how}
    kept = os.path.join(os.environ["APPDATA"], "Sokol", "iskanje.txt")
    if os.path.exists(kept):
        shutil.copy(kept, os.path.join(out, "iskanje-before.txt"))
    results, wanted = [], [x.strip() for x in o.parts.split(",") if x.strip()]
    for x in wanted:
        if x not in PARTS:
            stop(f"There is no part {x}. Parts: {', '.join(PARTS)}")
    try:
        with open(os.path.join(out, "log.txt"), "w", encoding="utf-8") as log:
            for name, (modules, minutes, what) in PARTS.items():
                for m in modules:
                    if o.only and o.only.split(".")[0] != m or not o.only and name not in wanted:
                        continue
                    print(f"\n############ {name}: {what} ({m})", flush=True)
                    run(m, o.only, env, minutes + (o.minutes if name in ("monkey", "server", "ordinary") else 0), log, results)
                    report(out, results, facts)    # after every part, so that something is there if the next one hangs the computer
    finally:
        if os.path.exists(os.path.join(out, "iskanje-before.txt")):
            shutil.copy(os.path.join(out, "iskanje-before.txt"), kept)
        elif os.path.exists(kept):
            os.remove(kept)
    if not results:
        stop("No case has this name. See --list.")
    count = report(out, results, facts)
    print(f"\n{count}\nReport: {os.path.join(out, 'report.md')}\nPictures: {os.path.join(out, 'pictures')}")
    sys.exit(1 if count["FAIL"] or count["ERROR"] else 0)


if __name__ == "__main__":
    main()
