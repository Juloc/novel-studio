"""Fetches the three models at fixed revisions into the models folder, in the layout of the Hugging Face cache, so that
the worker (HF_HOME, HF_HUB_OFFLINE=1) finds them. Standard library only. Progress goes to stdout as JSON lines
{"done": bytes, "total": bytes, "loaded": bytes of this run, "now": file}; a failure as {"error": "disk_full" | "download_failed"}.
Up to four connections: large files in ranges, small ones side by side. A break goes on where it was."""
import argparse
import concurrent.futures
import errno
import hashlib
import http.client
import json
import os
import ssl
import sys
import threading
import time
import urllib.error
import urllib.request

MODELS = (
    ("Qwen/Qwen3-TTS-12Hz-1.7B-VoiceDesign", "5ecdb67327fd37bb2e042aab12ff7391903235d3"),
    ("Qwen/Qwen3-TTS-12Hz-1.7B-Base", "fd4b254389122332181a7c3db7f27e918eec64e3"),
    ("openai/whisper-large-v3-turbo", "41f01f3fe87f28c78e2fbf8b568835947dd65ed9"),
)
ENDPOINT = "https://huggingface.co"
CHUNK = 1 << 20
TRIES = 5
CONNECTIONS = 4
SPLIT_OVER = 64 << 20  # a file larger than this is loaded in ranges
RANGE = 32 << 20


class Failed(Exception):
    pass


def say(value):
    print(json.dumps(value), flush=True)


def safe_name(name):
    parts = name.split("/")
    return bool(name) and "\\" not in name and ":" not in name and all(p not in ("", ".", "..") for p in parts)


def listing(endpoint, repo, revision):
    """[(file name, size, sha256 or None)]; the sha256 is known for the large files."""
    with urllib.request.urlopen(f"{endpoint}/api/models/{repo}/revision/{revision}?blobs=true", timeout=60) as r:
        info = json.load(r)
    files = []
    for entry in info["siblings"]:
        name, size = entry["rfilename"], entry["size"]
        if not safe_name(name):
            raise Failed(f"the hub names a file that is not allowed: {name!r}")
        files.append((name, size, (entry.get("lfs") or {}).get("sha256")))
    return files


class Progress:
    """done: bytes that are on disk; loaded: bytes received from the network in this run (the program's speed comes from it)."""

    def __init__(self, total, every=0.5):
        self.total, self.done, self.loaded, self.every, self.said = total, 0, 0, every, 0.0
        self.now = ""
        self.lock = threading.Lock()

    def add(self, count, force=False, loaded=False, now=None):
        with self.lock:
            self.done += count
            if loaded:
                self.loaded += count
            if now is not None:
                self.now = now
            at = time.monotonic()
            if force or at - self.said >= self.every:
                self.said = at
                say({"done": self.done, "total": self.total, "loaded": self.loaded, "now": self.now})


def replace(source, target, wait=time.sleep):
    """os.replace; on Windows a virus scanner can hold a fresh file for a moment, so a refusal is tried again."""
    for attempt in range(1, 20):
        try:
            return os.replace(source, target)
        except PermissionError:
            wait(min(attempt, 5) * 0.1)
    os.replace(source, target)


def sha256_of(path):
    digest = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(CHUNK), b""):
            digest.update(block)
    return digest.hexdigest()


def remove(*paths):
    for path in paths:
        try:
            os.remove(path)
        except FileNotFoundError:
            pass


class Part:
    """One file in the making: target.part, and, when it is loaded in several ranges, target.part.map with the bytes
    each range has. A .part without a map is one contiguous beginning (also the one an older version left)."""

    def __init__(self, url, target, size, sha256, split_over, range_size):
        self.url, self.target, self.size, self.sha256 = url, target, size, sha256
        self.name = url.rsplit("/", 1)[-1]
        self.path, self.map = target + ".part", target + ".part.map"
        self.range_size = range_size if size > split_over else max(size, 1)
        self.lock = threading.Lock()
        self.done = [0] * max(1, -(-size // self.range_size))
        self.owner = None  # the server ignores Range: this thread alone loads the whole file
        self.saved = 0.0
        self.left = len(self.done)

    def length(self, i):
        return min(self.range_size, self.size - i * self.range_size)

    def open(self):
        """Reads what an earlier run left, and writes the map before anything is written out of order."""
        have = os.path.getsize(self.path) if os.path.exists(self.path) else 0
        saved = self.read_map() if os.path.exists(self.map) else None
        if have > self.size or (os.path.exists(self.map) and saved is None):
            remove(self.path, self.map)  # what is where in the file is not known
            have, saved = 0, None
        for i in range(len(self.done)):
            there = max(0, min(self.length(i), have - i * self.range_size))
            self.done[i] = there if saved is None else max(0, min(saved[i], there))
        with open(self.path, "ab"):
            pass
        self.save(force=True)

    def read_map(self):
        try:
            with open(self.map, encoding="ascii") as f:
                value = json.load(f)
            done = value["done"]
            if value["size"] != self.size or value["range"] != self.range_size or len(done) != len(self.done):
                return None
            return [int(d) for d in done]
        except (ValueError, KeyError, TypeError):
            return None

    def save(self, force=False):
        with self.lock:
            now = time.monotonic()
            if len(self.done) < 2 or (not force and now - self.saved < 1):
                return
            self.saved = now
            with open(self.map + ".new", "w", encoding="ascii") as f:
                json.dump({"size": self.size, "range": self.range_size, "done": self.done}, f)
            replace(self.map + ".new", self.map)

    def others_load_it(self):
        return self.owner not in (None, threading.get_ident())

    def finish(self):
        if os.path.getsize(self.path) != self.size or (self.sha256 and sha256_of(self.path) != self.sha256):
            remove(self.path, self.map)
            raise Failed(f"{self.name}: the file is not what the hub says")
        replace(self.path, self.target)
        remove(self.map)


class Stopped(Exception):
    """Another task failed; this one ends."""


def receive(part, i, progress, stop):
    """One request for what range i still lacks."""
    if part.owner:  # without Range there is no going on: the whole file from the start
        progress.add(-part.done[0])
        part.done[0] = 0
    start = i * part.range_size + part.done[i]
    end = i * part.range_size + part.length(i)
    headers = {}
    if not part.owner and (start > 0 or end < part.size):
        headers["Range"] = f"bytes={start}-{end - 1}"
    with urllib.request.urlopen(urllib.request.Request(part.url, headers=headers), timeout=60) as response:
        if headers and response.status != 206:  # the server sends it all
            with part.lock:
                if part.owner:
                    return
                part.owner = threading.get_ident()
                progress.add(-sum(part.done))
                part.done, part.range_size = [0], max(part.size, 1)
            remove(part.map)
            with open(part.path, "wb"):
                pass
            i, start, end = 0, 0, part.size
        with open(part.path, "r+b") as f:
            f.seek(start)
            while start < end:
                if stop.is_set():
                    raise Stopped()
                block = response.read(min(CHUNK, end - start))
                if not block:
                    raise Failed("the connection ended early")
                f.write(block)
                f.flush()
                start += len(block)
                with part.lock:
                    if part.others_load_it():
                        return
                    part.done[i] += len(block)
                progress.add(len(block), loaded=True, now=part.name)
                part.save()


def load_range(part, i, progress, stop, wait):
    tries = 0
    while True:
        if stop.is_set():
            raise Stopped()
        if part.others_load_it():
            return
        if part.owner:
            i = 0
        if part.done[i] >= part.length(i):
            return
        try:
            receive(part, i, progress, stop)
        except (urllib.error.URLError, http.client.HTTPException, ssl.SSLError, Failed, ConnectionError, TimeoutError) as e:
            tries += 1
            if tries >= TRIES:
                raise Failed(f"{part.name}: {e}") from None
            wait(2 * tries)


def load(parts, progress, wait, connections=CONNECTIONS):
    """All ranges of all files, in order, at most `connections` at once; a file is checked when its last range is there."""
    stop = threading.Event()

    def task(part, i):
        try:
            load_range(part, i, progress, stop, wait)
            with part.lock:
                part.left -= 1
                last = part.left == 0
            if last and not stop.is_set():
                part.finish()
        except BaseException:
            stop.set()
            raise

    with concurrent.futures.ThreadPoolExecutor(connections) as pool:
        tasks = [pool.submit(task, part, i) for part in parts for i in range(len(part.done))]
        concurrent.futures.wait(tasks, return_when=concurrent.futures.FIRST_EXCEPTION)
        if stop.is_set():
            pool.shutdown(cancel_futures=True)
    errors = [t.exception() for t in tasks if not t.cancelled() and t.exception()]
    for part in parts:
        if errors and os.path.exists(part.path):
            part.save(force=True)
    if errors:
        raise next((e for e in errors if not isinstance(e, Stopped)), errors[0])


def fetch_file(url, target, size, sha256, progress, wait=time.sleep, split_over=SPLIT_OVER, range_size=RANGE):
    """Into target.part, continued with Range requests after a break; checked, then renamed to target."""
    part = Part(url, target, size, sha256, split_over, range_size)
    part.open()
    progress.add(sum(part.done))
    load([part], progress, wait)


def fetch(models_dir, models=MODELS, endpoint=ENDPOINT, wait=time.sleep, split_over=SPLIT_OVER, range_size=RANGE):
    plan = [(repo, revision, listing(endpoint, repo, revision)) for repo, revision in models]
    progress = Progress(sum(size for _, _, files in plan for _, size, _ in files))
    parts, there = [], 0
    for repo, revision, files in plan:
        root = os.path.join(models_dir, "hub", "models--" + repo.replace("/", "--"))
        snapshot = os.path.join(root, "snapshots", revision)
        for name, size, sha256 in files:
            target = os.path.join(snapshot, *name.split("/"))
            os.makedirs(os.path.dirname(target), exist_ok=True)
            if os.path.exists(target) and os.path.getsize(target) == size:
                there += size
                continue
            part = Part(f"{endpoint}/{repo}/resolve/{revision}/{name}", target, size, sha256, split_over, range_size)
            part.open()
            there += sum(part.done)
            parts.append(part)
    progress.add(there, force=True)
    load(parts, progress, wait)
    for repo, revision, _ in plan:
        root = os.path.join(models_dir, "hub", "models--" + repo.replace("/", "--"))
        os.makedirs(os.path.join(root, "refs"), exist_ok=True)
        with open(os.path.join(root, "refs", "main"), "w", encoding="ascii", newline="") as f:
            f.write(revision)
    progress.add(0, force=True)


def main(argv=None):
    parser = argparse.ArgumentParser(description="Fetches the models of the Novel Studio worker.")
    parser.add_argument("--models", required=True, help="folder of the models (the worker's HF_HOME)")
    args = parser.parse_args(argv)
    try:
        fetch(os.path.abspath(args.models))
    except OSError as e:
        if e.errno == errno.ENOSPC:
            say({"error": "disk_full"})
            return 2
        name = f" ({os.path.basename(e.filename)})" if e.filename else ""
        print(f"download failed: {type(e).__name__}: {getattr(e, 'reason', e.strerror)}{name}", file=sys.stderr)
        say({"error": "download_failed"})
        return 1
    except (Failed, ValueError, KeyError) as e:
        print(f"download failed: {e}", file=sys.stderr)
        say({"error": "download_failed"})
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
