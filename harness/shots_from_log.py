"""Takes the pictures out of a log of GitHub Actions, for an agent that cannot download artifacts.

    python harness/shots_from_log.py log.txt pictures
"""
import base64, os, re, sys

if len(sys.argv) != 3:
    sys.exit(__doc__)
os.makedirs(sys.argv[2], exist_ok=True)
with open(sys.argv[1], encoding="utf-8", errors="replace") as f:
    for name, data in re.findall(r"<<PNG ([\w.-]+) ([\w+/=]+) PNG>>", f.read()):
        with open(os.path.join(sys.argv[2], name + ".png"), "wb") as g:
            g.write(base64.b64decode(data))
        print(name + ".png")
