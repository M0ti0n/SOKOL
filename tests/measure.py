"""Test 14 of docs/PLAN.md: 200,000 drawings. How long the first list takes, how much memory, and how much processor when nothing happens."""
import json, os, subprocess, sys, tempfile, threading, time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from helper import Sokol, ask, until, write
from sova import Sova

N = int(sys.argv[1]) if len(sys.argv) > 1 else 200_000
PORT = 8098


def usage(pid):
    t = subprocess.run(["powershell", "-NoProfile", "-Command", f"$p = Get-Process -Id {pid}; '{{0}} {{1}} {{2}} {{3}}' -f $p.WorkingSet64, $p.PeakWorkingSet64, $p.PrivateMemorySize64, [int64]$p.TotalProcessorTime.TotalMilliseconds"], capture_output=True, text=True).stdout
    return [int(x) for x in t.split()]


top = os.path.realpath(tempfile.mkdtemp(prefix="sokol-200k-"))
d = os.path.join(top, "Narocila")


def make(k):
    for i in range(k, N, 8):
        o = i // 60                                       # an order has 60 drawings, and as many files that do not count
        write(os.path.join(d, str(2016 + o % 10), f"N{16 + o % 10}-{o:04d} Peskalni stroj", "RISBE" if i % 2 else "", f"{1500 + o}-{i % 60:02d}-10 Prirobnica Ø120 čšž.dwg"), "")
        write(os.path.join(d, str(2016 + o % 10), f"N{16 + o % 10}-{o:04d} Peskalni stroj", "Ponudbe", f"{i}.pdf"), "")


t = time.time()
l = [threading.Thread(target=make, args=(k,)) for k in range(8)]
[x.start() for x in l]
[x.join() for x in l]
print(f"{N} drawings and {N} other files made in {time.time() - t:.0f} s", flush=True)

sova = Sova()
s = Sokol(d, sova.url, port=PORT)
t = time.time()
until(lambda: sova.files("narocila") is not None, 900, "the whole list", 0.5)
sent = time.time() - t
until(lambda: s.status()["folders"][0]["listed"], 10)
first = s.status()["folders"][0]
print(f"first list: {first['seconds']} s; SOVA has everything after {sent:.1f} s", flush=True)
assert first["files"] == 2 * N and first["drawings"] == N == len(sova.files("narocila")), first
time.sleep(20)
a = usage(s.p.pid)
time.sleep(120)
b = usage(s.p.pid)
share = (b[3] - a[3]) / 120_000 * 100
t = time.time()
write(os.path.join(d, "nova.dwg"))
until(lambda: "nova.dwg" in sova.files("narocila"), 10)
change = time.time() - t
assert sova.errors == [], sova.errors
times = []
for q in ("p", "pr", "prirobnica", "1606-10", "16061002", "n20-0100 prirobnica", "peskalni stroj", "nicesar takega", "", "*.pdf", "stroj 2020 10"):
    for sort in ("", "name", "path"):
        t = time.time()
        code, x = ask(PORT, "/api/search", {"q": q, "sort": sort, "limit": 1000})
        times.append(((time.time() - t) * 1000, x["ms"], q, sort, x["found"]))
        assert code == 200
times.sort(reverse=True)
print("slowest searches (whole ms, in the server ms, words, order, found):", *times[:6], sep="\n    ")
middle = times[len(times) // 2][0]
print(f"""
| Measured with {2 * N:,} files, half of them drawings | |
|---|---|
| first list made | {first['seconds']} s |
| SOVA has the whole list | {sent:.0f} s after the start |
| memory in use afterwards (working set) | {b[0] / 1e6:.0f} MB |
| private memory afterwards | {b[2] / 1e6:.0f} MB |
| most memory at any time (peak working set) | {b[1] / 1e6:.0f} MB |
| processor when nothing happens | {share:.2f} % of one core |
| a new drawing is in SOVA after | {change:.1f} s |
| a search: usual / slowest | {middle:.0f} ms / {times[0][0]:.0f} ms |
| processor cores of this computer | {os.cpu_count()} |
""", flush=True)
s.stop()
assert b[1] < 400e6, "more than 400 MB"
assert times[0][0] < 1000, "a search takes more than a second"
assert share < 1, "more than 1 % of the processor"
