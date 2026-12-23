"""fetch.py against a stand-in hub on localhost."""
import contextlib
import hashlib
import io
import json
import os
import tempfile
import threading
import unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

import helpers  # noqa: F401  (the worker's modules on the path)
import fetch

FILES = {"config.json": b'{"a": 1}', "speech/model.safetensors": os.urandom(300000)}


class FakeHub:
    def __init__(self, files):
        self.files, self.ranges, self.cut = dict(files), [], 0  # cut: so many downloads stop half way
        self.wrong = False
        hub = self

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *args):
                pass

            def do_GET(self):
                if self.path.startswith("/api/models/"):
                    siblings = [{"rfilename": n, "size": len(d),
                                 **({"lfs": {"sha256": hashlib.sha256(d).hexdigest()}} if "safe" in n else {})}
                                for n, d in hub.files.items()]
                    body = json.dumps({"siblings": siblings}).encode()
                    return self.send(200, body)
                name = self.path.split("/resolve/rev1/", 1)[1]
                data = hub.files[name]
                if hub.wrong:
                    data = bytes(len(data))
                given = self.headers.get("Range")
                hub.ranges.append((name, given))
                start = int(given[6:-1]) if given else 0
                if hub.cut:
                    hub.cut -= 1
                    self.send_response(206 if given else 200)
                    self.send_header("Content-Length", str(len(data) - start))
                    self.end_headers()
                    self.wfile.write(data[start:start + (len(data) - start) // 2])
                    self.close_connection = True
                    return
                self.send(206 if given else 200, data[start:])

            def send(self, status, body):
                self.send_response(status)
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)

        self.server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        threading.Thread(target=self.server.serve_forever, daemon=True).start()
        self.url = f"http://127.0.0.1:{self.server.server_port}"

    def close(self):
        self.server.shutdown()
        self.server.server_close()


class Fetch(unittest.TestCase):
    def setUp(self):
        self.hub = FakeHub(FILES)
        self.folder = tempfile.TemporaryDirectory()
        self.addCleanup(self.hub.close)
        self.addCleanup(self.folder.cleanup)
        self.snapshot = os.path.join(self.folder.name, "hub", "models--a--b", "snapshots", "rev1")

    def run_fetch(self):
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            fetch.fetch(self.folder.name, [("a/b", "rev1")], self.hub.url, wait=lambda s: None)
        return [json.loads(line) for line in out.getvalue().splitlines()]

    def read(self, name):
        with open(os.path.join(self.snapshot, *name.split("/")), "rb") as f:
            return f.read()

    def test_layout_progress_and_nothing_twice(self):
        lines = self.run_fetch()
        total = sum(len(d) for d in FILES.values())
        self.assertEqual(lines[-1], {"done": total, "total": total})
        for name, data in FILES.items():
            self.assertEqual(self.read(name), data)
        with open(os.path.join(self.folder.name, "hub", "models--a--b", "refs", "main"), encoding="ascii") as f:
            self.assertEqual(f.read(), "rev1")
        self.hub.ranges.clear()
        self.assertEqual(self.run_fetch()[-1]["done"], total)
        self.assertEqual(self.hub.ranges, [])

    def test_goes_on_after_a_break(self):
        self.hub.files = {"speech/model.safetensors": FILES["speech/model.safetensors"]}
        self.hub.cut = 1
        self.run_fetch()
        self.assertEqual(self.read("speech/model.safetensors"), FILES["speech/model.safetensors"])
        self.assertEqual(self.hub.ranges[-1][1], f"bytes={len(FILES['speech/model.safetensors']) // 2}-")

    def test_goes_on_from_a_part_of_an_earlier_run(self):
        data = FILES["speech/model.safetensors"]
        self.hub.files = {"speech/model.safetensors": data}
        os.makedirs(os.path.join(self.snapshot, "speech"))
        with open(os.path.join(self.snapshot, "speech", "model.safetensors.part"), "wb") as f:
            f.write(data[:1000])
        self.run_fetch()
        self.assertEqual(self.hub.ranges, [("speech/model.safetensors", "bytes=1000-")])
        self.assertEqual(self.read("speech/model.safetensors"), data)

    def test_a_wrong_hash_is_refused(self):
        self.hub.files = {"speech/model.safetensors": FILES["speech/model.safetensors"]}
        self.hub.wrong = True
        with self.assertRaises(fetch.Failed):
            self.run_fetch()
        self.assertFalse(os.path.exists(os.path.join(self.snapshot, "speech", "model.safetensors")))

    def test_names_that_leave_the_folder_are_refused(self):
        for name in ("../x", "a/../../x", "/etc/x", "c:\\x", "a\\b"):
            self.assertFalse(fetch.safe_name(name), name)


if __name__ == "__main__":
    unittest.main()
