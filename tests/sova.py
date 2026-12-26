"""A small imitation of SOVA: it does with the messages what docs/PROTOCOL.md says, and is stricter about mistakes than SOVA has to be.

It also remembers everything it was told, so that tests can ask whether a drawing was ever missing. Only standard Python."""
import http.server, json, re, socket, ssl, threading, time


class Sova:
    def __init__(self, key="sova_test", port=0, certificate=None):
        self.key, self.lock = key, threading.RLock()
        self.live, self.loading = {}, {}          # root -> {"run", "n", "files"}
        self.took, self.errors, self.history = {}, [], []
        self.trouble = None                       # a function (message) -> a status, "lost", ("slow", seconds) or None
        self.requests, self.repeated, self.biggest = [], 0, 0
        self.busy = self.together = 0
        self.open = set()                         # connections: they end when the server is switched off
        outer = self

        class Handler(http.server.BaseHTTPRequestHandler):
            protocol_version = "HTTP/1.1"

            def setup(self):
                super().setup()
                outer.open.add(self.connection)

            def finish(self):
                outer.open.discard(self.connection)
                super().finish()

            def log_message(self, *a):
                pass

            def answer(self, code, body):
                b = json.dumps(body).encode()
                self.send_response(code)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(b)))
                self.end_headers()
                self.wfile.write(b)

            def do_POST(self):
                b = self.rfile.read(int(self.headers["Content-Length"]))
                with outer.lock:
                    outer.busy += 1
                    outer.together = max(outer.together, outer.busy)
                try:
                    r = outer.receive(self.path, self.headers, b)
                    if r is None:                 # taken, but the answer is lost
                        self.close_connection = True
                        self.connection.close()
                    else:
                        self.answer(*r)
                except OSError:
                    pass
                finally:
                    with outer.lock:
                        outer.busy -= 1

        class Server(http.server.ThreadingHTTPServer):
            daemon_threads, allow_reuse_address = True, True

            def handle_error(self, *a):
                pass

        def make(p):
            s = Server(("127.0.0.1", p), Handler)
            if certificate:
                c = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
                c.load_cert_chain(*certificate)
                s.socket = c.wrap_socket(s.socket, server_side=True, do_handshake_on_connect=False)
            return s

        self.make, self.scheme = make, "https" if certificate else "http"
        self.http, self.port = None, port
        self.on()

    # -- the server itself
    def on(self):
        self.http = self.make(self.port)
        self.port = self.http.server_address[1]
        threading.Thread(target=self.http.serve_forever, args=(0.05,), daemon=True).start()

    def off(self):
        self.http.shutdown()
        self.http.server_close()
        self.http = None
        for c in list(self.open):
            try:
                c.shutdown(socket.SHUT_RDWR)
            except OSError:
                pass

    @property
    def url(self):
        return f"{self.scheme}://127.0.0.1:{self.port}"

    def receive(self, path, headers, b):
        if path != "/api/files":
            return 404, {}
        if headers.get("Authorization") != "Bearer " + self.key:
            self.requests.append((time.time(), "401", None))
            return 401, {}
        self.biggest = max(self.biggest, len(b))
        m = json.loads(b.decode("utf-8"))
        what = self.trouble(m) if self.trouble else None
        if isinstance(what, tuple):
            time.sleep(what[1])
            what = None
        with self.lock:
            if isinstance(what, int):
                self.requests.append((time.time(), str(what), m["kind"]))
                return what, {"need": "full"} if what == 409 else {}
            r = self.take(m, len(b))
            self.requests.append((time.time(), str(r[0]), m["kind"]))
            if r[0] == 400:
                self.errors.append(b[:300])
        return None if what == "lost" else r

    # -- the agreement
    @staticmethod
    def good(p):
        return isinstance(p, str) and 0 < len(p) <= 32767 and "\\" not in p and "\0" not in p and all(x not in ("", ".", "..") for x in p.split("/"))

    @staticmethod
    def good_file(f):
        return isinstance(f["s"], int) and f["s"] >= 0 and re.fullmatch(r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ", f["t"])

    def take(self, m, size=0):
        ok, full = (200, {"ok": True}), (409, {"need": "full"})
        allowed = {"start": set(), "part": {"files"}, "done": {"count"}, "changes": {"items"}, "hello": {"count", "version"}}
        try:
            kind, root, run, n = m["kind"], m["root"], m["run"], m["n"]
            if m["v"] != 1 or size > 500_000 or set(m) != {"v", "kind", "root", "run", "n"} | allowed[kind] or not re.fullmatch(r"[a-z0-9][a-z0-9-]{0,39}", root) or not re.fullmatch(r"[0-9a-f]{32}", run) or type(n) is not int:
                return 400, {}
            self.took[kind] = self.took.get(kind, 0) + 1
            if kind == "start":
                if n != 0:
                    return 400, {}
                self.loading[root] = {"run": run, "n": 0, "files": {}}
                return ok
            if kind in ("part", "done"):
                x, y = self.loading.get(root), self.live.get(root)
                if x is None or x["run"] != run:
                    if y and y["run"] == run and n <= y["n"]:
                        self.repeated += 1
                        return ok
                    return full
                if n == x["n"]:
                    self.repeated += 1
                    return ok
                if n != x["n"] + 1:
                    return full
                if kind == "done":
                    if m["count"] != len(x["files"]):
                        self.errors.append(f"wrong count {m['count']} instead of {len(x['files'])}")
                        return full
                    self.live[root] = {**self.loading.pop(root), "n": n}
                    self.history.append((time.time(), root, "whole", len(x["files"])))
                    return ok
                for f in m["files"]:
                    if set(f) != {"p", "s", "t"} or not self.good(f["p"]) or not self.good_file(f):
                        return 400, {}
                    x["files"][f["p"]] = (f["s"], f["t"])
                x["n"] = n
                return ok
            x = self.live.get(root)
            if x is None or x["run"] != run:
                return full
            if kind == "hello":
                if n == x["n"] and m["count"] != len(x["files"]):
                    self.errors.append(f"hello says {m['count']}, the list has {len(x['files'])}")
                return ok if n == x["n"] and m["count"] == len(x["files"]) else full
            if n <= x["n"]:
                self.repeated += 1
                return ok
            if n != x["n"] + 1:
                return full
            files = x["files"]
            for i in m["items"]:
                if not self.good(i["p"]):
                    return 400, {}
                if i["op"] == "put":
                    if set(i) != {"op", "p", "s", "t"} or not self.good_file(i):
                        return 400, {}
                    files[i["p"]] = (i["s"], i["t"])
                elif set(i) != {"op", "p"}:
                    return 400, {}
                elif i["op"] == "del":
                    if files.pop(i["p"], None) is None:
                        self.errors.append("del of an unknown file " + i["p"])
                elif i["op"] == "deldir":
                    gone = [p for p in files if p.startswith(i["p"] + "/")]
                    if not gone:
                        self.errors.append("deldir of an unknown folder " + i["p"])
                    for p in gone:
                        del files[p]
                else:
                    return 400, {}
                self.history.append((time.time(), root, i["op"], i["p"]))
            x["n"] = n
            return ok
        except (KeyError, TypeError, AttributeError):
            return 400, {}

    # -- for the tests
    def files(self, root):
        with self.lock:
            return dict(self.live[root]["files"]) if root in self.live else None
