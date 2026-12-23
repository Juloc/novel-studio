"""The app's door for the worker (docs/PIPELINE.md, "The worker"). The key is never printed."""
import http.client
import json
import threading
import urllib.error
import urllib.parse
import urllib.request

from errors import Dropped, Stopping

RETRY_AFTER = (1, 2, 5, 10, 20, 30, 30, 30)  # seconds; a lost connection is tried again this often
MAX_SOUND = 25 * 1024 * 1024


class Offline(Exception):
    """The app cannot be reached."""


class Refused(Exception):
    """The key is not accepted."""


class Rejected(Exception):
    """The app says no to this call."""

    def __init__(self, status, code):
        super().__init__(f"{status} {code}")
        self.status, self.code = status, code


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None  # a redirect would carry the key somewhere else


class Door:
    def __init__(self, url, key, stop=None, retry_after=RETRY_AFTER, timeout=60):
        self.root = url.rstrip("/") + "/api/worker/v1"
        self._key = key
        self.stop = stop or threading.Event()
        self.retry_after = retry_after
        self.timeout = timeout
        self._opener = urllib.request.build_opener(_NoRedirect)
        self.refused = False  # after the first 401 nothing is asked any more: the app counts wrong keys per address

    def _once(self, method, path, body, content_type, timeout):
        if self.refused:
            raise Refused("the app refused the key")
        headers = {"Authorization": "Bearer " + self._key}
        if content_type:
            headers["Content-Type"] = content_type
        request = urllib.request.Request(self.root + path, data=body, headers=headers, method=method)
        try:
            with self._opener.open(request, timeout=timeout) as response:
                return response.status, response.read(MAX_SOUND)
        except urllib.error.HTTPError as e:
            with e:
                try:
                    code = str(json.loads(e.read(4096)).get("error", ""))[:60]
                except (ValueError, AttributeError, OSError):
                    code = ""
            if e.code in (401, 403):
                self.refused = True
                raise Refused(f"the app refused the key ({e.code})") from None
            if e.code == 429 or e.code >= 500:
                raise Offline(f"the app answered {e.code}") from None
            raise Rejected(e.code, code) from None
        except (urllib.error.URLError, http.client.HTTPException, OSError) as e:
            raise Offline(str(getattr(e, "reason", e))) from None

    def _call(self, method, path, body=None, content_type=None, retry=True):
        waits = list(self.retry_after) if retry else []
        while True:
            try:
                return self._once(method, path, body, content_type, self.timeout)
            except Offline:
                if not waits:
                    raise
                if self.stop.wait(waits.pop(0)):
                    raise Stopping() from None

    def _json(self, method, path, value, retry=True):
        body = json.dumps(value, ensure_ascii=False).encode("utf-8")
        return self._call(method, path, body, "application/json; charset=utf-8", retry)

    def _task(self, task_id, tail):
        return f"/tasks/{urllib.parse.quote(str(task_id), safe='')}/{tail}"

    def take(self, kinds, name):
        """A task, or None when there is nothing to do. Not tried again here: the loop asks again anyway."""
        status, body = self._json("POST", "/tasks/take", {"kinds": kinds, "worker": name}, retry=False)
        return None if status == 204 else json.loads(body)

    def work_waits(self):
        """Whether the app has work now. An app that cannot say so (an older one, or no answer) counts as yes."""
        try:
            now = json.loads(self._call("GET", "/now", retry=False)[1])
            return bool(now["current"] or now["next"])
        except (Offline, Rejected, ValueError, KeyError, TypeError):
            return True

    def state(self, name, version, phase):
        """What the worker does right now (only with --events)."""
        self._json("POST", "/state", {"name": name, "version": version, "phase": phase}, retry=False)

    def _for_task(self, call):
        try:
            return call()
        except Rejected as e:
            if e.status in (404, 410):
                raise Dropped() from None
            raise

    def alive(self, task_id):
        self._for_task(lambda: self._call("POST", self._task(task_id, "alive"), b"", retry=False))

    def sound(self, sound_hash):
        return self._call("GET", "/sounds/" + urllib.parse.quote(sound_hash, safe=""))[1]

    def put(self, task_id, name, data, content_type):
        path = self._task(task_id, "files/" + urllib.parse.quote(name, safe=""))
        self._for_task(lambda: self._call("PUT", path, data, content_type))

    def done(self, task_id, output):
        self._for_task(lambda: self._json("POST", self._task(task_id, "done"), {"output": output}))

    def failed(self, task_id, code, message):
        self._for_task(lambda: self._json("POST", self._task(task_id, "failed"), {"code": code, "message": message}))
