"""Translating against a stand-in Ollama: the real one is never asked and no model is needed."""
import json
import os
import tempfile
import threading
import unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

import helpers  # noqa: F401  (the path to the worker's modules)
import translator
from door import Door
from errors import Stopping
from fake_door import FakeDoor
import main

LARGE, SMALL = translator.LARGE, translator.SMALL


class FakeOllama:
    """Answers /api/tags, /api/chat and /api/generate. `answer` makes the text of a chat from the numbered lines."""

    def __init__(self, models=(LARGE,), port=0, answer=None):
        self.models, self.chats, self.unloaded = list(models), [], []
        self.answer = answer or (lambda lines: "\n".join(f"[{i}] Zeile {i}." for i, _ in lines))
        self.hold = threading.Event()
        self.hold.set()
        fake = self

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *args):
                pass

            def reply(self, value):
                body = json.dumps(value).encode()
                self.send_response(200)
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)

            def do_GET(self):
                self.reply({"models": [{"name": name} for name in fake.models]})

            def do_POST(self):
                value = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
                if self.path == "/api/generate":
                    fake.unloaded.append((value["model"], value["keep_alive"]))
                    return self.reply({})
                fake.chats.append(value)
                fake.hold.wait(20)
                text = value["messages"][0]["content"].split("\n\n\n", 1)[1]
                lines = [(int(l[1:l.index("]")]), l[l.index("]") + 2:]) for l in text.splitlines()]
                try:
                    self.reply({"message": {"content": fake.answer(lines)}})
                except OSError:
                    pass  # the worker cut the connection

        self.server = ThreadingHTTPServer(("127.0.0.1", port), Handler)
        self.server.daemon_threads = True
        self.url = f"http://127.0.0.1:{self.server.server_address[1]}"
        threading.Thread(target=self.server.serve_forever, daemon=True).start()

    def close(self):
        self.hold.set()
        self.server.shutdown()
        self.server.server_close()


class FakeProcess:
    """`ollama serve` as the worker starts it: a stand-in that listens where OLLAMA_HOST says."""

    def __init__(self, command, env, **more):
        self.command, self.env, self.more = command, env, more
        self.ollama = FakeOllama(port=int(env["OLLAMA_HOST"].rsplit(":", 1)[1]))
        self.ended = False

    def poll(self):
        return 0 if self.ended else None

    def end(self):
        self.ended = True
        self.ollama.close()


class Case(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.addCleanup(self.folder.cleanup)
        self.started = []

    def fake(self, **more):
        ollama = FakeOllama(**more)
        self.addCleanup(ollama.close)
        return ollama

    def manifest(self, name):
        path = os.path.join(self.folder.name, "manifests", "registry.ollama.ai", "library", *name.split(":"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        open(path, "w").close()

    def start(self, command, env, **more):
        process = FakeProcess(command, env, **more)
        self.started.append(process)
        self.addCleanup(lambda: process.ended or process.end())
        return process

    def translator(self, usual="http://127.0.0.1:1", free=8.0, card=(15.0, 16.0), **more):
        return translator.Translator(lambda _: None, usual=usual, exe="ollama.exe", env={"OLLAMA_MODELS": self.folder.name},
                                     popen=self.start, card=lambda: card, free=lambda: free, end=lambda p: p.end(), **more)


def go():
    pass


class Text(unittest.TestCase):
    def test_the_prompt_numbers_the_lines(self):
        made = translator.prompt("ja", "de", ["朝だ。", "行こう。"])
        self.assertTrue(made.startswith("You are a professional Japanese (ja) to German (de) translator."))
        self.assertTrue(made.endswith("into German:\n\n\n[1] 朝だ。\n[2] 行こう。"))

    def test_numbered_lines_are_read(self):
        self.assertEqual({1: "Eins.", 3: "Drei."}, translator.parse("Hier:\n[1] Eins.\n [3]Drei.\n[3] Nochmal\n[9] Neun\n[2]", 3))
        self.assertEqual({1: "Ganz allein."}, translator.parse("\nGanz allein.\n", 1))
        self.assertEqual({}, translator.parse("Ohne Nummern.", 2))


class Server(Case):
    def test_a_running_Ollama_is_used_and_never_ended(self):
        running = self.fake()
        t = self.translator(usual=running.url)
        self.assertEqual([(3, "Zeile 1."), (4, "Zeile 2.")], t.translate("ja", "de", [(3, "朝だ。"), (4, "行こう。")], go))
        chat = running.chats[0]
        self.assertEqual((LARGE, {"temperature": 0, "num_ctx": 8192}, False), (chat["model"], chat["options"], chat["stream"]))
        t.release()
        self.assertEqual([(LARGE, 0)], running.unloaded)
        self.assertEqual([], self.started)
        self.assertEqual(LARGE, t.model())

    def test_else_the_installed_one_is_started_and_ended(self):
        self.manifest(SMALL)
        t = self.translator()
        self.assertEqual(SMALL, t.model())
        self.assertEqual([], self.started)  # looking starts nothing
        t.translate("ja", "de", [(1, "朝だ。")], go)
        process = self.started[0]
        self.assertEqual(["ollama.exe", "serve"], process.command)
        self.assertEqual(("1", self.folder.name, True), (process.env["OLLAMA_NOPRUNE"], process.env["OLLAMA_MODELS"],
                                                         process.env["OLLAMA_HOST"].startswith("127.0.0.1:")))
        t.translate("ja", "de", [(2, "朝だ。")], go)
        self.assertEqual(1, len(self.started))
        t.release()
        self.assertTrue(process.ended)

    def test_missing_and_foreign_lines_are_asked_once_more_alone(self):
        def answer(lines):
            if len(lines) == 1:
                return "Allein: " + lines[0][1] if lines[0][1] == "b" else "[1] Nachgeholt."
            return "[1] Ja.\n[2] Es ist 朝."
        running = self.fake(answer=answer)
        t = self.translator(usual=running.url)
        self.assertEqual([(1, "Ja."), (2, "Allein: b"), (3, "Nachgeholt.")],
                         t.translate("ja", "de", [(1, "a"), (2, "b"), (3, "c")], go))
        self.assertEqual(3, len(running.chats))

    def test_which_model_and_whether_at_all(self):
        self.assertIsNone(self.translator().model())
        self.manifest(LARGE)
        self.manifest(SMALL)
        self.assertEqual(LARGE, self.translator().model())
        self.assertEqual(SMALL, self.translator(card=(7.0, 8.0)).model())
        self.assertFalse(self.translator(free=1.0).ready())
        self.assertFalse(self.translator(card=(2.0, 16.0)).ready())
        self.assertTrue(self.translator(card=(2.0, 16.0)).ready(ours_on_card=True))

    def test_it_is_looked_for_again_after_a_while(self):
        now = [0.0]
        t = self.translator(clock=lambda: now[0])
        self.assertIsNone(t.model())
        self.manifest(LARGE)
        self.assertIsNone(t.model())
        now[0] = 61.0
        self.assertEqual(LARGE, t.model())

    def test_a_stop_cuts_the_request(self):
        running = self.fake()
        running.hold.clear()
        t = self.translator(usual=running.url)
        calls = []

        def check():
            calls.append(1)
            if len(calls) > 3:
                raise Stopping()

        with self.assertRaises(Stopping):
            t.translate("ja", "de", [(1, "朝だ。")], check)


class Card:
    squeezed = False
    beside = True
    used = 0.0

    def __init__(self, room=True, loaded=()):
        self.room, self.loaded, self.drops = room, dict.fromkeys(loaded), 0

    def fits(self, name):
        return self.room

    def free(self):
        return 1.0

    def need(self, name):
        return 5.0

    def drop(self):
        self.drops += 1
        self.loaded.clear()

    rest = relieve = drop


class Loop(Case):
    def setUp(self):
        super().setUp()
        self.door = FakeDoor()
        self.addCleanup(self.door.close)
        self.ollama = self.fake()

    def runner(self, card, **more):
        stop = threading.Event()
        return main.Runner(Door(self.door.url, "test-key", stop), card, None, None, self.folder.name, stop,
                           translator=self.translator(usual=self.ollama.url), **more)

    def task(self, task_id):
        self.door.add_task(task_id, "translate", {"source": "ja", "target": "de", "lines": [{"n": 7, "text": "朝だ。"}]})

    def test_the_voice_models_leave_the_card_and_the_answer_goes_back(self):
        self.task("t1")
        card = Card(loaded=["voice"])
        runner = self.runner(card)
        self.assertTrue(runner.one())
        self.assertEqual({"lines": [{"n": 7, "text": "Zeile 1."}]}, self.door.done["t1"])
        self.assertEqual(1, card.drops)
        self.assertEqual([], self.ollama.unloaded)  # the next batch may follow
        self.assertFalse(runner.one())
        self.assertEqual([(LARGE, 0)], self.ollama.unloaded)

    def test_short_memory_for_voices_does_not_stop_a_translation(self):
        self.door.add_task("v", "clip", {})
        self.task("t2")
        runner = self.runner(Card(room=False))
        self.assertTrue(runner.one())
        self.assertIn("t2", self.door.done)
        self.assertFalse(runner.one())  # the voices wait for memory
        self.assertEqual(["v"], [t["id"] for t in self.door.queue])

    def test_without_Ollama_the_kind_is_not_asked_for(self):
        self.task("t3")
        self.ollama.models = []
        self.assertFalse(self.runner(Card()).one())
        self.assertEqual(["t3"], [t["id"] for t in self.door.queue])

    def test_an_Ollama_that_fails_the_task_says_so(self):
        self.task("t4")
        self.ollama.answer = lambda lines: (_ for _ in ()).throw(OSError())
        runner = self.runner(Card())
        self.assertTrue(runner.one())
        self.assertEqual("translator", self.door.failed["t4"]["code"])


if __name__ == "__main__":
    unittest.main()
