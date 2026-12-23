"""Translating a batch of lines with Ollama and TranslateGemma on this PC (docs/WORKER.md). Standard library only;
Ollama is only ever spoken to over 127.0.0.1, and nothing is downloaded."""
import http.client
import json
import os
import re
import socket
import subprocess
import sys
import threading
import time
import urllib.parse

import machine
from models import LANGUAGES

LARGE, SMALL = "translategemma:12b", "translategemma:4b"
USUAL = "http://127.0.0.1:11434"
CARD_NEEDS = {LARGE: 10.0, SMALL: 5.0}  # GB of graphics memory with a context of CONTEXT tokens
LARGE_CARD = 11.0  # a card with less takes the small model when both are there
MEMORY = 2.0  # GB of free main memory to translate
CONTEXT = 8192
KEEP = "20s"  # a worker that is ended hard frees the card this long after its last question
LOOK_AGAIN = 60  # seconds: whether Ollama and a model are there is not asked before every task
MAX_ANSWER = 4 * 1024 * 1024
NO_WINDOW = 0x08000000 if sys.platform == "win32" else 0
NUMBERED = re.compile(r"\s*\[(\d{1,4})\]\s*(.*)")
FOREIGN = re.compile("[\u3041-\u3096\u30a1-\u30fa\u3400-\u4dbf\u4e00-\u9fff\uac00-\ud7a3\uff66-\uff9d\u1100-\u11ff]")


class TranslatorError(Exception):
    """Ollama did not translate; the message holds no path and no text of a chapter."""


def prompt(source, target, texts):
    """The one message the model gets: it was the one that worked best in a test."""
    a, b = LANGUAGES[source], LANGUAGES[target]
    head = (f"You are a professional {a} ({source}) to {b} ({target}) translator. Your goal is to accurately convey "
            f"the meaning and nuances of the original {a} text while adhering to {b} grammar, vocabulary, and "
            f"cultural sensitivities.\nProduce only the {b} translation, without any additional explanations or "
            "commentary. Keep the number in brackets at the start of each line, one line of translation per line. "
            f"Please translate the following {a} text into {b}:\n\n\n")
    return head + "\n".join(f"[{i}] {' '.join(text.split())}" for i, text in enumerate(texts, 1))


def parse(answer, count):
    """{number: translation} of the "[n] " lines. One line alone may come without its number."""
    found = {}
    for line in answer.splitlines():
        match = NUMBERED.match(line)
        if match:
            number, text = int(match.group(1)), match.group(2).strip()
            if 1 <= number <= count and number not in found and text:
                found[number] = text
    if count == 1 and not found:
        text = " ".join(part.strip() for part in answer.splitlines() if part.strip())
        if text and not NUMBERED.match(text):
            found[1] = text
    return found


def card_gb():
    """(free, total) graphics memory in GB, or None when the system does not tell."""
    try:
        out = subprocess.run(["nvidia-smi", "--query-gpu=memory.free,memory.total", "--format=csv,noheader,nounits"],
                             capture_output=True, text=True, timeout=10, creationflags=NO_WINDOW).stdout
        free, total = out.splitlines()[0].split(",")
        return int(free) / 1024, int(total) / 1024
    except (OSError, subprocess.SubprocessError, ValueError, IndexError):
        return None


def installed_exe(env):
    """The installed Ollama, or None."""
    local = env.get("LOCALAPPDATA")
    path = os.path.join(local, "Programs", "Ollama", "ollama.exe") if local else ""
    return path if path and os.path.isfile(path) else None


def free_port():
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def end_tree(process):
    """Ends the server this worker started, with the processes it started itself."""
    if process.poll() is None and sys.platform == "win32":
        try:
            subprocess.run(["taskkill", "/T", "/F", "/PID", str(process.pid)], capture_output=True, timeout=20,
                           creationflags=NO_WINDOW)
        except (OSError, subprocess.SubprocessError):
            pass
    if process.poll() is None:
        process.kill()
    try:
        process.wait(20)
    except subprocess.TimeoutExpired:
        pass


def request(base, method, path, value=None, check=None, timeout=600):
    """One call to Ollama, answered as JSON. While it waits, check() is asked five times a second; when that raises,
    the connection is cut, so Ollama stops working on it."""
    parts = urllib.parse.urlsplit(base)
    connection = http.client.HTTPConnection(parts.hostname, parts.port, timeout=timeout)
    result = {}
    try:
        connection.connect()
        link = connection.sock

        def run():
            try:
                body = None if value is None else json.dumps(value).encode("utf-8")
                connection.request(method, path, body, {"Content-Type": "application/json"} if body else {})
                response = connection.getresponse()
                result["answer"] = (response.status, response.read(MAX_ANSWER))
            except Exception as e:  # said below, in the thread that asked
                result["error"] = e

        thread = threading.Thread(target=run, daemon=True)
        thread.start()
        try:
            while thread.is_alive():
                thread.join(0.2)
                if check:
                    check()
        except BaseException:
            try:
                link.shutdown(socket.SHUT_RDWR)
            except OSError:
                pass
            thread.join(5)
            raise
        if "answer" not in result:
            raise TranslatorError("Ollama did not answer")
        status, data = result["answer"]
        if status != 200:
            raise TranslatorError(f"Ollama answered {status}")
        return json.loads(data)
    except (OSError, ValueError, http.client.HTTPException) as e:
        raise TranslatorError(f"Ollama cannot be asked ({type(e).__name__})") from None
    finally:
        connection.close()


class Translator:
    """A running Ollama on the usual port is used as it is; else the installed one is started on a port of its own,
    and only what was started here is ended."""

    def __init__(self, log, usual=USUAL, exe=None, env=None, popen=subprocess.Popen, card=card_gb,
                 free=machine.free_gb, clock=time.monotonic, end=end_tree, start_seconds=60):
        self.log, self.usual, self.popen, self.card, self.free, self.clock, self.end = log, usual, popen, card, free, clock, end
        self.env = os.environ if env is None else env
        self.exe = exe or installed_exe(self.env)
        self.start_seconds = start_seconds
        self.own = None  # (process, address) of the server started here
        self.loaded = None  # (address, model) asked since the last release
        self._model = None
        self._looked = None

    # ---- what is there ----

    def _names(self, base):
        try:
            return {str(m.get("name", "")) for m in request(base, "GET", "/api/tags", timeout=3)["models"]}
        except (TranslatorError, KeyError, TypeError, AttributeError):
            return None

    def _on_disk(self):
        """The models of an installed Ollama that is not running, from their manifests."""
        folder = self.env.get("OLLAMA_MODELS") or os.path.join(os.path.expanduser("~"), ".ollama", "models")
        library = os.path.join(folder, "manifests", "registry.ollama.ai", "library")
        return {name for name in (LARGE, SMALL) if os.path.isfile(os.path.join(library, *name.split(":")))}

    def _look(self):
        names = self._names(self.own[1]) if self.own else None
        if names is None:
            names = self._names(self.usual)
        if names is None:
            names = self._on_disk() if self.exe else set()
        if LARGE in names and SMALL in names:
            card = self.card()
            return SMALL if card and card[1] < LARGE_CARD else LARGE
        return LARGE if LARGE in names else SMALL if SMALL in names else None

    def model(self):
        """The model to translate with, or None when this PC cannot; looked for anew now and then."""
        if self._looked is None or self.clock() - self._looked >= LOOK_AGAIN:
            self._model, self._looked = self._look(), self.clock()
        return self._model

    def fits(self):
        """Whether there is room now: main memory, and graphics memory unless the model is on the card already."""
        model = self.model()
        if model is None or self.free() < MEMORY:
            return False
        if self.loaded:
            return True
        card = self.card()
        return card is None or card[0] >= min(CARD_NEEDS[model], card[1] - 1.0)

    def ready(self, ours_on_card=False):
        """Whether a task may be taken. Models of this worker on the card do not count: they leave before."""
        if ours_on_card:
            return self.model() is not None and self.free() >= MEMORY
        return self.fits()

    # ---- translating ----

    def _serve(self, check):
        if self.own and self.own[0].poll() is None:
            return self.own[1]
        self.own = None
        if self._names(self.usual) is not None:
            return self.usual
        if not self.exe:
            raise TranslatorError("Ollama is not installed")
        port = free_port()
        env = dict(self.env)
        env.update(OLLAMA_HOST=f"127.0.0.1:{port}", OLLAMA_NOPRUNE="1")
        self.log(f"starting Ollama on port {port}")
        try:
            process = self.popen([self.exe, "serve"], env=env, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                                 stderr=subprocess.DEVNULL, creationflags=NO_WINDOW)
        except OSError:
            raise TranslatorError("Ollama could not be started") from None
        self.own = (process, f"http://127.0.0.1:{port}")
        until = self.clock() + self.start_seconds
        while self._names(self.own[1]) is None:
            if process.poll() is not None or self.clock() > until:
                self._stop()
                raise TranslatorError("Ollama did not start")
            check()
            time.sleep(0.2)
        return self.own[1]

    def _ask(self, base, model, source, target, texts, check):
        answer = request(base, "POST", "/api/chat", {
            "model": model, "messages": [{"role": "user", "content": prompt(source, target, texts)}], "stream": False,
            "keep_alive": KEEP, "options": {"temperature": 0, "num_ctx": CONTEXT}}, check)
        try:
            return parse(str(answer["message"]["content"]), len(texts))
        except (KeyError, TypeError):
            raise TranslatorError("Ollama's answer holds no text") from None

    def translate(self, source, target, lines, check):
        """lines: [(number, text)]. Returns [(number, translation)]; a line the model leaves out, or leaves in the
        other script, is asked once more alone."""
        model = self.model()
        if model is None:
            raise TranslatorError("there is no model to translate with")
        check()
        base = self._serve(check)
        self.loaded = (base, model)
        got = self._ask(base, model, source, target, [text for _, text in lines], check)
        for index, (_, text) in enumerate(lines, 1):
            if index not in got or FOREIGN.search(got[index]):
                check()
                alone = self._ask(base, model, source, target, [text], check).get(1)
                if alone:
                    got[index] = alone
        self.log(f"translated {len(got)} of {len(lines)} lines with {model}")
        return [(number, got[index]) for index, (number, _) in enumerate(lines, 1) if index in got]

    # ---- letting go ----

    def release(self):
        """The model leaves the card, and a server started here ends."""
        if self.loaded:
            base, model = self.loaded
            self.loaded = None
            try:
                request(base, "POST", "/api/generate", {"model": model, "keep_alive": 0}, timeout=10)
            except TranslatorError as e:
                self.log(f"the model could not be let go: {e}")
        self._stop()

    def _stop(self):
        if self.own:
            process, _ = self.own
            self.own = None
            self.end(process)
