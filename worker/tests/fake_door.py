"""A stand-in for the app's door: hands out tasks, takes the files. Standard library only."""
import hashlib
import json
import threading
import urllib.parse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PREFIX = "/api/worker/v1"


class FakeDoor:
    def __init__(self, key="test-key"):
        self.key = key
        self.queue = []  # tasks still to hand out
        self.sounds = {}  # hash -> bytes
        self.files = {}  # task id -> {name: (content type, bytes)}
        self.done = {}
        self.states = []
        self.failed = {}
        self.calls = []  # (method, path)
        self.gone = set()  # task ids answered with 410
        self.now = None  # what GET /now answers; None: an app without it (404)
        self.drop_next = 0  # so many connections are cut without an answer
        self.lock = threading.Lock()
        door = self

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *args):
                pass

            def answer(self, status, value=None, content_type="application/json"):
                body = b"" if value is None else value if isinstance(value, bytes) else json.dumps(value).encode()
                self.send_response(status)
                if status != 204:
                    self.send_header("Content-Type", content_type)
                    self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)

            def handle_any(self):
                length = int(self.headers.get("Content-Length") or 0)
                body = self.rfile.read(length)
                with door.lock:
                    door.calls.append((self.command, self.path))
                    if door.drop_next:
                        door.drop_next -= 1
                        self.close_connection = True
                        return
                if self.headers.get("Authorization") != "Bearer " + door.key:
                    return self.answer(401, {"error": "unauthorized", "message": "no"})
                if not self.path.startswith(PREFIX):
                    return self.answer(404, {"error": "not_found", "message": "no"})
                parts = [urllib.parse.unquote(p) for p in self.path[len(PREFIX):].strip("/").split("/")]
                if self.command == "POST" and parts == ["tasks", "take"]:
                    with door.lock:
                        kinds = json.loads(body)["kinds"]
                        task = next((t for t in door.queue if t["kind"] in kinds), None)
                        if task:
                            door.queue.remove(task)
                    return self.answer(200, task) if task else self.answer(204)
                if self.command == "GET" and parts[0] == "sounds":
                    if parts[1] not in door.sounds:
                        return self.answer(404, {"error": "not_found", "message": "no"})
                    return self.answer(200, door.sounds[parts[1]], "audio/flac")
                if self.command == "POST" and parts == ["state"]:
                    door.states.append(json.loads(body))
                    return self.answer(204)
                if self.command == "GET" and parts == ["now"] and door.now is not None:
                    return self.answer(200, door.now)
                if len(parts) < 2:
                    return self.answer(404, {"error": "not_found", "message": "no"})
                task_id = parts[1]
                if task_id in door.gone:
                    return self.answer(410, {"error": "gone", "message": "no"})
                if self.command == "PUT" and parts[2] == "files":
                    door.files.setdefault(task_id, {})[parts[3]] = (self.headers.get("Content-Type"), body)
                    return self.answer(204)
                if parts[2] == "alive":
                    return self.answer(204)
                if parts[2] == "done":
                    output = json.loads(body)["output"]
                    named = [e["file"] for e in output.get("clips", output.get("lines", [])) if "file" in e]
                    named += [output["file"]] if "file" in output else []
                    if any(n not in door.files.get(task_id, {}) for n in named):
                        return self.answer(409, {"error": "files_missing", "message": "no"})
                    door.done[task_id] = output
                    return self.answer(204)
                if parts[2] == "failed":
                    door.failed[task_id] = json.loads(body)
                    return self.answer(204)
                return self.answer(404, {"error": "not_found", "message": "no"})

            do_GET = do_POST = do_PUT = handle_any

        self.server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.url = f"http://127.0.0.1:{self.server.server_address[1]}"
        threading.Thread(target=self.server.serve_forever, daemon=True).start()

    def add_task(self, task_id, kind, input, lease=300):
        self.queue.append({"id": task_id, "kind": kind, "lease": lease, "input": input})

    def add_sound(self, data):
        sound_hash = hashlib.sha256(data).hexdigest()
        self.sounds[sound_hash] = data
        return sound_hash

    def close(self):
        self.server.shutdown()
        self.server.server_close()
