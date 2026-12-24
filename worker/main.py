"""The worker: asks the app for tasks and answers them with translations and sound. See docs/WORKER.md."""
import argparse
import os
import signal
import sys
import tempfile
import threading
import time
import traceback
import urllib.parse

import machine
from door import Door, Offline, Refused, Rejected
from errors import BadInput, Dropped, OutOfCardMemory, Stopping
from events import Events, Silent
from models import DESIGN, FLOOR, Card, Listener, Voices
from translator import Translator, TranslatorError

KINDS = ["clip", "speak", "mix"]
ALIVE_EVERY = 60


def log(message):
    print(time.strftime("%H:%M:%S"), message, flush=True)


class Lease:
    """Says "alive" beside the work and notices when the task is no longer wanted."""

    def __init__(self, door, task, every=None):
        self.door, self.task_id = door, task["id"]
        self.every = every or min(ALIVE_EVERY, max(1, task.get("lease", 300) / 4))
        self.dropped = threading.Event()
        self._end = threading.Event()
        self._thread = threading.Thread(target=self._run, daemon=True)

    def _run(self):
        while not self._end.wait(self.every):
            try:
                self.door.alive(self.task_id)
            except Dropped:
                self.dropped.set()
                return
            except Refused:  # the door asks nothing more; the work ends at its next step
                return
            except Exception as e:  # a lost connection: the next round tries again
                log(f"alive did not arrive: {type(e).__name__}")

    def __enter__(self):
        self._thread.start()
        return self

    def __exit__(self, *args):
        self._end.set()


class Runner:
    def __init__(self, door, card, voices, listener, cache, stop, name="worker", poll=5.0, idle=300.0, alive=None, events=None,
                 translator=None):
        self.door, self.card, self.voices, self.listener = door, card, voices, listener
        self.translator = translator
        self.cache, self.stop, self.name = cache, stop, name
        self.poll, self.idle, self.alive = poll, idle, alive
        self.lease = None
        self.kind = None
        self.events = events or Silent()
        self._offline = self._short = False

    def check(self):
        if self.stop.is_set():
            raise Stopping()
        if self.door.refused:
            raise Refused("the app refused the key")
        if self.lease and self.lease.dropped.is_set():
            raise Dropped()

    def memory(self, name=None):
        """For the line of a wait: how much main memory is free and needed, in GB."""
        if name is None:
            short = getattr(self.card, "short", None)
        else:
            need = getattr(self.card, "need", None)
            short = (self.card.free(), need(name)) if need else None
        return {"free": round(short[0], 1), "need": round(short[1], 1)} if short else {}

    def loading(self, on):
        if on:
            self.events.set("working", self.kind, loading=True)
        else:
            self.events.set("working", self.kind)

    def wait(self, seconds):
        self.events.set("waiting", self.kind, **self.memory())
        self.stop.wait(seconds)
        self.check()

    def resumed(self):
        """The wait for main memory is over."""
        self.events.set("working", self.kind)

    def one(self):
        """Asks once and does the task, if there is one. True when there was one."""
        # translating needs little main memory and another model: the memory for voices does not stop it
        kinds = ["translate"] if self.translator and self.translator.ready(bool(self.card.loaded)) else []
        short = not self.card.loaded and not self.card.fits(DESIGN)
        if short:
            if not self._short:
                log(f"only {self.card.free():.1f} GB main memory free, taking no task for voices for now")
        else:
            kinds += KINDS
        self._short = short
        if not kinds:
            return self.nothing(short)
        try:
            task = self.door.take(kinds, self.name)
        except (Offline, Rejected, ValueError) as e:
            if not self._offline:
                log(f"the app cannot be asked: {e}")
            self._offline = True
            self.events.set("offline")
            return False
        if self._offline:
            log("the app answers again")
            self._offline = False
        if task is None:
            return self.nothing(short)
        self.do(task)
        return True

    def nothing(self, short):
        """No task was taken: the translation's model leaves the card, and the state says why nothing happens."""
        if self.translator:
            self.translator.release()
        # with nothing to do nobody waits for memory
        if short and self.door.work_waits():
            self.events.set("waiting", **self.memory(DESIGN))
        else:
            self.events.set("ready")
        return False

    def make_room(self, kind):
        """Before a translation the voice models leave the card; before anything else the translation's model does."""
        if kind != "translate":
            if self.translator:
                self.translator.release()
            return
        self.card.drop()
        waited = False
        while self.translator and self.translator.model() and not self.translator.fits():
            if not waited:
                log("waiting for room to translate")
            waited = True
            self.events.set("waiting", kind)
            self.stop.wait(10)
            self.check()
        if waited:
            self.events.set("working", kind)

    def do(self, task):
        from tasks import Work
        started = time.monotonic()
        log(f"task {task['id']} ({task.get('kind')})")
        self.kind = task.get("kind")
        self.events.set("working", self.kind)
        try:
            with Lease(self.door, task, self.alive) as self.lease:
                try:
                    self.make_room(self.kind)
                    work = Work(self.door, self.voices, self.listener, self.cache, self.check, log, self.translator)
                    output = work.run(task)
                    self.check()
                    self.door.done(task["id"], output)
                    log(f"task {task['id']} done in {time.monotonic() - started:.1f} s")
                except (Dropped, Stopping, Refused, Offline):
                    raise
                except BadInput as e:
                    self.fail(task, "bad_input", str(e))
                except TranslatorError as e:
                    self.translator.release()
                    self.fail(task, "translator", str(e))
                except OutOfCardMemory:
                    self.card.drop()
                    self.fail(task, "out_of_memory", "the graphics card has not enough memory")
                except Rejected as e:
                    self.fail(task, "rejected", f"the app answered {e}")
                except Exception as e:
                    traceback.print_exc()
                    self.card.drop()
                    self.fail(task, "worker_error", type(e).__name__)  # no more: a message may hold local paths
        except Dropped:
            log(f"task {task['id']} is no longer wanted")
        except Stopping:
            log(f"stopped in task {task['id']}; the app gives it out again when its lease ends")
        except Offline as e:
            log(f"task {task['id']} given up, the app cannot be reached: {e}")
            self.events.set("offline")
        finally:
            self.lease = self.kind = None
            self.card.used = time.monotonic()

    def fail(self, task, code, message):
        log(f"task {task['id']} failed: {code}: {message}")
        try:
            self.door.failed(task["id"], code, message[:500])
        except Rejected as e:
            log(f"the app did not take the failure: {e}")

    def run(self):
        while not self.stop.is_set():
            if self.one():
                continue
            if self.card.squeezed:
                self.card.relieve()
            if (self.card.loaded or not self.card.beside) and time.monotonic() - self.card.used > self.idle:
                self.card.rest()
            self.stop.wait(self.poll)
        self.card.drop()
        if self.translator:
            self.translator.release()


def arguments(argv=None):
    parser = argparse.ArgumentParser(description="Novel Studio worker. NOVEL_STUDIO_URL and NOVEL_STUDIO_KEY "
                                                 "come from the environment.")
    parser.add_argument("--name", default="worker", help="name shown in the app: a-z, 0-9 and -")
    parser.add_argument("--models", help="folder of the models (sets HF_HOME)")
    parser.add_argument("--cache", default=os.path.join(tempfile.gettempdir(), "novel-studio-worker"),
                        help="folder for fetched sounds")
    parser.add_argument("--poll", type=float, default=5.0, help="seconds between two asks when idle")
    parser.add_argument("--idle-minutes", type=float, default=5.0, help="a model is let go after this idle time")
    parser.add_argument("--min-free-gb", type=float, default=FLOOR,
                        help="main memory in GB that stays free: nothing is loaded that would take more")
    parser.add_argument("--events", action="store_true",
                        help="for the speaking program: one JSON line per change, and the state told to the app")
    args = parser.parse_args(argv)
    import re
    if not re.fullmatch(r"[a-z0-9-]{1,60}", args.name):
        parser.error("--name: 1 to 60 of a-z, 0-9 and -")
    return args


def main(argv=None):
    args = arguments(argv)
    url, key = os.environ.get("NOVEL_STUDIO_URL", ""), os.environ.get("NOVEL_STUDIO_KEY", "")
    if not url or not key:
        log("set NOVEL_STUDIO_URL and NOVEL_STUDIO_KEY")
        return 2
    parts = urllib.parse.urlsplit(url)
    if parts.scheme not in ("http", "https") or not parts.netloc or parts.username or parts.password:
        log("NOVEL_STUDIO_URL must be an http or https address without a name or password in it")
        return 2
    if parts.scheme == "http" and parts.hostname not in ("localhost", "127.0.0.1", "::1"):
        log("warning: without https the key crosses the network readable")
    if args.models:
        os.environ["HF_HOME"] = os.path.abspath(args.models)  # before the model libraries are imported
    os.environ.setdefault("HF_HUB_DISABLE_TELEMETRY", "1")
    os.environ.setdefault("HF_HUB_DISABLE_SYMLINKS_WARNING", "1")
    machine.lower_priority()

    stop = threading.Event()

    def on_signal(number, frame):
        if stop.is_set():
            raise KeyboardInterrupt()  # asked twice: now
        stop.set()
        log("stopping after the current step")

    for name in ("SIGINT", "SIGTERM", "SIGBREAK"):
        if hasattr(signal, name):
            signal.signal(getattr(signal, name), on_signal)

    runner = None
    card = Card(log, lambda seconds: runner.wait(seconds), args.min_free_gb)
    door = Door(url, key, stop)
    events = Events(door, args.name, os.environ.get("NOVEL_STUDIO_VERSION", ""), out=print) if args.events else Silent()
    translator = Translator(log)
    runner = Runner(door, card, Voices(card), Listener(card), args.cache, stop, args.name,
                    args.poll, args.idle_minutes * 60, events=events, translator=translator)
    card.resumed = runner.resumed
    card.loading = runner.loading

    def guard():
        while not stop.wait(1):
            card.watch(time.monotonic())

    threading.Thread(target=guard, daemon=True).start()
    log("ready")
    try:
        runner.run()
    except Refused as e:
        log(f"{e}: make a new key in the app's settings")
        events.set("refused")
        return 3
    except KeyboardInterrupt:
        return 130
    finally:
        translator.release()  # however it ends, a server started here ends with it
    log("stopped")
    return 0


if __name__ == "__main__":
    sys.exit(main())
