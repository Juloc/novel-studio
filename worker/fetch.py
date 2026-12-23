"""Fetches the three models at fixed revisions into the models folder, in the layout of the Hugging Face cache, so that
the worker (HF_HOME, HF_HUB_OFFLINE=1) finds them. Standard library only. Progress goes to stdout as JSON lines
{"done": bytes, "total": bytes}; a failure as {"error": "disk_full" | "download_failed"}. A break goes on where it was."""
import argparse
import errno
import hashlib
import json
import os
import sys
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
    def __init__(self, total, every=0.5):
        self.total, self.done, self.every, self.said = total, 0, every, 0.0

    def add(self, count, force=False):
        self.done += count
        now = time.monotonic()
        if force or now - self.said >= self.every:
            self.said = now
            say({"done": self.done, "total": self.total})


def sha256_of(path):
    digest = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(CHUNK), b""):
            digest.update(block)
    return digest.hexdigest()


def fetch_file(url, target, size, sha256, progress, wait=time.sleep):
    """Into target.part, continued with a Range request after a break; checked, then renamed to target."""
    part = target + ".part"
    have = os.path.getsize(part) if os.path.exists(part) else 0
    if have > size:
        os.remove(part)
        have = 0
    progress.add(have)
    tries = 0
    while have < size:
        try:
            headers = {"Range": f"bytes={have}-"} if have else {}
            with urllib.request.urlopen(urllib.request.Request(url, headers=headers), timeout=60) as response:
                if have and response.status != 206:  # the server sends it all again
                    progress.add(-have)
                    have = 0
                with open(part, "ab" if have else "wb") as f:
                    while True:
                        block = response.read(CHUNK)
                        if not block:
                            break
                        f.write(block)
                        have += len(block)
                        progress.add(len(block))
            if have < size:
                raise Failed("the connection ended early")
        except (urllib.error.URLError, Failed, ConnectionError, TimeoutError) as e:
            tries += 1
            if tries >= TRIES:
                raise Failed(f"{url.rsplit('/', 1)[-1]}: {e}") from None
            wait(2 * tries)
    if have != size or (sha256 and sha256_of(part) != sha256):
        os.remove(part)
        raise Failed(f"{url.rsplit('/', 1)[-1]}: the file is not what the hub says")
    os.replace(part, target)


def fetch(models_dir, models=MODELS, endpoint=ENDPOINT, wait=time.sleep):
    plan = [(repo, revision, listing(endpoint, repo, revision)) for repo, revision in models]
    progress = Progress(sum(size for _, _, files in plan for _, size, _ in files))
    for repo, revision, files in plan:
        root = os.path.join(models_dir, "hub", "models--" + repo.replace("/", "--"))
        snapshot = os.path.join(root, "snapshots", revision)
        for name, size, sha256 in files:
            target = os.path.join(snapshot, *name.split("/"))
            os.makedirs(os.path.dirname(target), exist_ok=True)
            if os.path.exists(target) and os.path.getsize(target) == size:
                progress.add(size)
                continue
            fetch_file(f"{endpoint}/{repo}/resolve/{revision}/{name}", target, size, sha256, progress, wait)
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
        print(f"download failed: {type(e).__name__}: {getattr(e, 'reason', e.strerror)}", file=sys.stderr)
        say({"error": "download_failed"})
        return 1
    except (Failed, ValueError, KeyError) as e:
        print(f"download failed: {e}", file=sys.stderr)
        say({"error": "download_failed"})
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
