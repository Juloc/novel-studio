"""fetch.py against a stand-in hub on localhost."""
import contextlib
import errno
import hashlib
import io
import json
import os
import tempfile
import threading
import time
import unittest
import unittest.mock
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

import helpers  # noqa: F401  (the worker's modules on the path)
import fetch

FILES = {"config.json": b'{"a": 1}', "speech/model.safetensors": os.urandom(300000)}


class FakeHub:
    def __init__(self, files):
        self.files, self.ranges, self.cut = dict(files), [], 0  # cut: so many downloads stop half way
        self.wrong = False
        self.no_ranges = False  # the server answers 200 with everything
        self.at_once, self.most = 0, 0
        self.slow = 0.0
        self.lock = threading.Lock()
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
                first, _, last = (given or "bytes=0-")[6:].partition("-")
                if hub.no_ranges:
                    given, first, last = None, "0", ""
                start, end = int(first), int(last) + 1 if last else len(data)
                body = data[start:end]
                with hub.lock:
                    hub.at_once += 1
                    hub.most = max(hub.most, hub.at_once)
                    cut, hub.cut = hub.cut > 0, max(0, hub.cut - 1)
                try:
                    time.sleep(hub.slow)
                    self.send_response(206 if given else 200)
                    self.send_header("Content-Length", str(len(body)))
                    self.end_headers()
                    if cut:
                        self.wfile.write(body[:len(body) // 2])
                        self.close_connection = True
                    else:
                        self.wfile.write(body)
                except ConnectionError:
                    self.close_connection = True
                finally:
                    with hub.lock:
                        hub.at_once -= 1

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

    def run_fetch(self, **sizes):
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            fetch.fetch(self.folder.name, [("a/b", "rev1")], self.hub.url, wait=lambda s: None, **sizes)
        return [json.loads(line) for line in out.getvalue().splitlines()]

    def read(self, name):
        with open(os.path.join(self.snapshot, *name.split("/")), "rb") as f:
            return f.read()

    def test_layout_progress_and_nothing_twice(self):
        lines = self.run_fetch()
        total = sum(len(d) for d in FILES.values())
        self.assertEqual((lines[-1]["done"], lines[-1]["total"], lines[-1]["loaded"]), (total, total, total))
        for name, data in FILES.items():
            self.assertEqual(self.read(name), data)
        with open(os.path.join(self.folder.name, "hub", "models--a--b", "refs", "main"), encoding="ascii") as f:
            self.assertEqual(f.read(), "rev1")
        self.hub.ranges.clear()
        self.assertEqual(self.run_fetch()[-1]["done"], total)
        self.assertEqual(self.hub.ranges, [])

    def test_a_file_held_for_a_moment_is_replaced_all_the_same(self):
        real, refused = os.replace, []

        def held(source, target):
            if len(refused) < 3:
                refused.append(target)
                raise PermissionError(errno.EACCES, "held", source)
            real(source, target)

        with unittest.mock.patch.object(fetch.os, "replace", held), unittest.mock.patch.object(fetch.time, "sleep"):
            self.run_fetch()
        self.assertEqual(len(refused), 3)
        for name, data in FILES.items():
            self.assertEqual(self.read(name), data)

    def test_goes_on_after_a_break(self):
        self.hub.files = {"speech/model.safetensors": FILES["speech/model.safetensors"]}
        self.hub.cut = 1
        self.run_fetch()
        self.assertEqual(self.read("speech/model.safetensors"), FILES["speech/model.safetensors"])
        size = len(FILES["speech/model.safetensors"])
        self.assertEqual(self.hub.ranges[-1][1], f"bytes={size // 2}-{size - 1}")

    def test_goes_on_from_a_part_of_an_earlier_run(self):
        data = FILES["speech/model.safetensors"]
        self.hub.files = {"speech/model.safetensors": data}
        os.makedirs(os.path.join(self.snapshot, "speech"))
        with open(os.path.join(self.snapshot, "speech", "model.safetensors.part"), "wb") as f:
            f.write(data[:1000])
        self.run_fetch()
        self.assertEqual(self.hub.ranges, [("speech/model.safetensors", f"bytes=1000-{len(data) - 1}")])
        self.assertEqual(self.read("speech/model.safetensors"), data)

    SMALL = {"split_over": 50000, "range_size": 40000}  # 300000 bytes are 8 ranges

    def big(self):
        data = FILES["speech/model.safetensors"]
        self.hub.files = {"speech/model.safetensors": data}
        return data, os.path.join(self.snapshot, "speech", "model.safetensors")

    def test_a_large_file_comes_in_ranges_over_at_most_four_connections(self):
        data, target = self.big()
        self.hub.slow = 0.02
        lines = self.run_fetch(**self.SMALL)
        self.assertEqual(self.read("speech/model.safetensors"), data)
        self.assertEqual(len(self.hub.ranges), 8)
        self.assertTrue(1 < self.hub.most <= fetch.CONNECTIONS, self.hub.most)
        self.assertEqual(lines[-1]["done"], len(data))
        self.assertFalse(os.path.exists(target + ".part") or os.path.exists(target + ".part.map"))

    def test_small_files_come_side_by_side(self):
        self.hub.files = {f"{i}.bin": os.urandom(2000) for i in range(12)}
        self.hub.slow = 0.02
        self.run_fetch()
        self.assertTrue(1 < self.hub.most <= fetch.CONNECTIONS, self.hub.most)

    def test_ranges_go_on_after_a_break_of_the_run(self):
        data, target = self.big()
        self.hub.cut = 1000  # every answer stops half way: the run gives up
        with self.assertRaises(fetch.Failed):
            self.run_fetch(**self.SMALL)
        self.assertTrue(os.path.exists(target + ".part.map"))
        with open(target + ".part.map", encoding="ascii") as f:
            done = sum(json.load(f)["done"])
        self.assertGreater(done, 0)
        self.hub.cut, self.hub.ranges = 0, []
        lines = self.run_fetch(**self.SMALL)
        self.assertEqual(self.read("speech/model.safetensors"), data)
        self.assertEqual(lines[0]["done"], done)
        self.assertEqual(lines[-1]["loaded"], len(data) - done)

    def test_a_part_of_the_present_version_is_continued_in_ranges(self):
        data, target = self.big()
        os.makedirs(os.path.dirname(target))
        with open(target + ".part", "wb") as f:
            f.write(data[:90000])  # two whole ranges and a bit of the third
        lines = self.run_fetch(**self.SMALL)
        self.assertEqual(self.read("speech/model.safetensors"), data)
        self.assertEqual(lines[-1]["loaded"], len(data) - 90000)
        self.assertNotIn("bytes=0-39999", [r for _, r in self.hub.ranges])

    def test_a_map_that_cannot_be_read_starts_the_file_again(self):
        data, target = self.big()
        os.makedirs(os.path.dirname(target))
        with open(target + ".part", "wb") as f:
            f.write(bytes(len(data)))
        with open(target + ".part.map", "w", encoding="ascii") as f:
            f.write("{")
        self.run_fetch(**self.SMALL)
        self.assertEqual(self.read("speech/model.safetensors"), data)

    def test_a_server_that_ignores_range(self):
        data, target = self.big()
        self.hub.no_ranges = True
        os.makedirs(os.path.dirname(target))
        with open(target + ".part", "wb") as f:
            f.write(data[:1000])
        lines = self.run_fetch(**self.SMALL)
        self.assertEqual(self.read("speech/model.safetensors"), data)
        self.assertEqual(lines[-1]["done"], len(data))
        self.assertFalse(os.path.exists(target + ".part.map"))

    def test_a_server_that_ignores_range_and_breaks(self):
        data, _ = self.big()
        self.hub.no_ranges, self.hub.cut = True, 2
        self.run_fetch(**self.SMALL)
        self.assertEqual(self.read("speech/model.safetensors"), data)

    def test_a_full_disk_is_said_as_such(self):
        out = io.StringIO()
        with unittest.mock.patch.object(fetch, "fetch", side_effect=OSError(errno.ENOSPC, "full")), contextlib.redirect_stdout(out):
            self.assertEqual(fetch.main(["--models", self.folder.name]), 2)
        self.assertEqual(json.loads(out.getvalue()), {"error": "disk_full"})

    def test_a_full_disk_in_a_task_ends_the_run(self):
        self.big()
        with unittest.mock.patch.object(fetch.Part, "save", side_effect=[None] + [OSError(errno.ENOSPC, "full")] * 99):
            with self.assertRaises(OSError) as raised:
                self.run_fetch(**self.SMALL)
        self.assertEqual(raised.exception.errno, errno.ENOSPC)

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
