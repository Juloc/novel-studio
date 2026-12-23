"""With --events: one JSON line per change for the speaking program on stdout, and the same told to the app
(POST /state) when the worker is ready, working or waiting: at a change, else once a minute."""
import json
import threading

from door import Offline, Refused, Rejected

TOLD = ("ready", "working", "waiting")  # the program reports setup and problem, and the app sees an offline worker itself
AGAIN = 60


class Silent:
    """Without --events: nothing is said."""

    def set(self, state, kind=None):
        pass

    def close(self):
        pass


class Events:
    def __init__(self, door, name, version, again=AGAIN, out=print):
        self.door, self.name, self.version, self.again, self.out = door, name, version, again, out
        self.state = self.kind = None
        self._changed = threading.Event()
        self._end = threading.Event()
        self._thread = threading.Thread(target=self._tell, daemon=True)
        self._thread.start()

    def set(self, state, kind=None):
        if (state, kind) == (self.state, self.kind):
            return
        told = state != self.state
        self.state, self.kind = state, kind
        line = {"state": state, "kind": kind} if kind else {"state": state}
        self.out(json.dumps(line, separators=(",", ":")), flush=True)
        if told:
            self._changed.set()

    def close(self):
        self._end.set()
        self._changed.set()
        self._thread.join(5)

    def _tell(self):
        while True:
            self._changed.wait(self.again)
            self._changed.clear()
            if self._end.is_set():
                return
            state = self.state
            if state not in TOLD:
                continue
            try:
                self.door.state(self.name, self.version or "0", state)
            except (Offline, Refused, Rejected):
                pass  # the next change or the next minute says it again; an older app does not know this yet
