"""The client and the loop against the stand-in door; no graphics card: voices and listener are made up."""
import threading
import unittest

from helpers import tone
import mixer
from door import Door, Offline, Refused
from errors import Dropped, OutOfCardMemory
from fake_door import FakeDoor
import main


class Card:
    loaded = {}
    beside = True
    squeezed = False
    room = True
    used = 0.0

    def fits(self, name):
        return self.room

    def free(self):
        return 1.0

    def drop(self):
        pass

    rest = relieve = drop


class Voices:
    def __init__(self, room=5):
        self.room, self.calls = room, []

    def design(self, instruct, text, language, seed, max_tokens):
        self.calls.append(("design", seed, instruct))
        return tone(200, 1.5, tail=0.2), 24000

    def clone(self, lines, language, seed, max_tokens):
        self.calls.append(("clone", seed, [line[0] for line in lines]))
        if len(lines) > self.room:
            raise OutOfCardMemory()
        return [tone(150, 1.0, tail=0.2) for _ in lines], 24000


class Listener:
    """Hears what it is told to hear, one answer per call, then the last one again."""

    def __init__(self, *answers):
        self.answers = list(answers)

    def hear(self, x, sr, language):
        return self.answers.pop(0) if len(self.answers) > 1 else self.answers[0]


class LoopCase(unittest.TestCase):
    def setUp(self):
        import tempfile
        self.fake = FakeDoor()
        self.cache = tempfile.TemporaryDirectory()
        self.stop = threading.Event()
        self.door = Door(self.fake.url, "test-key", self.stop, retry_after=(0.01, 0.01, 0.01))
        self.addCleanup(self.fake.close)
        self.addCleanup(self.cache.cleanup)

    def runner(self, voices=None, listener=None, **more):
        return main.Runner(self.door, Card(), voices or Voices(), listener or Listener("Hallo Welt"),
                           self.cache.name, self.stop, **more)


class Client(LoopCase):
    def test_204_is_no_task(self):
        self.assertIsNone(self.door.take(["clip"], "worker"))
        self.assertFalse(self.runner().one())

    def test_410_drops(self):
        self.fake.gone.add("1")
        for call in (lambda: self.door.alive("1"), lambda: self.door.done("1", {}),
                     lambda: self.door.put("1", "x", b"x", "audio/flac")):
            self.assertRaises(Dropped, call)

    def test_lost_connection_is_tried_again(self):
        self.fake.drop_next = 2
        self.door.put("1", "x", b"data", "audio/flac")
        self.assertEqual(self.fake.files["1"]["x"], ("audio/flac", b"data"))
        self.assertEqual(len(self.fake.calls), 3)

    def test_gives_up_when_the_app_stays_away(self):
        self.fake.drop_next = 99
        self.assertRaises(Offline, self.door.done, "1", {})

    def test_wrong_key_and_it_is_not_in_the_error(self):
        door = Door(self.fake.url, "wrong-secret", retry_after=())
        with self.assertRaises(Refused) as caught:
            door.take(["clip"], "worker")
        self.assertNotIn("wrong-secret", str(caught.exception))


class Tasks(LoopCase):
    def clip_hash(self):
        return self.fake.add_sound(mixer.flac(tone(150, 1.0), 24000))

    def test_clip(self):
        voices = Voices()
        self.fake.add_task("c", "clip", {"language": "de", "description": "A man.", "mood": "calm",
                                         "text": "Hallo Welt", "seeds": [11, 12]})
        self.assertTrue(self.runner(voices).one())
        clips = self.fake.done["c"]["clips"]
        self.assertEqual([c["file"] for c in clips], ["clip-11", "clip-12"])
        self.assertEqual((clips[0]["words"], clips[0]["cut"]), (1.0, False))
        self.assertAlmostEqual(clips[0]["pitch"], 200, delta=4)
        self.assertEqual(voices.calls[0][2], "A man. Calm and even.")
        self.assertEqual(self.fake.files["c"]["clip-11"][0], "audio/flac")

    def lines(self, count):
        clip = self.clip_hash()
        return [{"id": str(i), "text": "Hallo Welt", "clip": clip, "clipText": "x", "seed": 1000} for i in range(count)]

    def test_speak_tries_wrong_words_again_and_keeps_the_best(self):
        voices = Voices()
        listener = Listener("Hallo Welt", "Hallo", "nichts", "Hallo Welt und", "nichts")
        self.fake.add_task("s", "speak", {"language": "de", "names": [], "lines": self.lines(3)})
        self.runner(voices, listener).one()
        got = self.fake.done["s"]["lines"]
        self.assertEqual([c[1] for c in voices.calls], [1000, 1001, 1002])
        self.assertEqual([line["tries"] for line in got], [1, 3, 3])
        self.assertEqual((got[1]["heard"], got[1]["words"]), ("Hallo Welt und", 0.667))  # the best try, not the last
        self.assertEqual(got[2]["words"], 0.0)
        self.assertEqual(sorted(self.fake.files["s"]), ["line-0", "line-1", "line-2"])

    def test_full_card_makes_smaller_groups(self):
        voices = Voices(room=2)
        self.fake.add_task("s", "speak", {"language": "de", "lines": self.lines(5)})
        self.runner(voices).one()
        self.assertEqual(len(self.fake.done["s"]["lines"]), 5)
        self.assertEqual([len(c[2]) for c in voices.calls], [5, 2, 3, 1, 2])

    def test_full_card_with_one_line_fails(self):
        self.fake.add_task("s", "speak", {"language": "de", "lines": self.lines(1)})
        self.runner(Voices(room=0)).one()
        self.assertEqual(self.fake.failed["s"]["code"], "out_of_memory")

    def test_mix(self):
        clip = self.clip_hash()
        self.fake.add_task("m", "mix", {"title": "K", "album": "A", "track": 1, "language": "de",
                                        "items": [{"id": "1", "sound": clip, "pause": 250},
                                                  {"id": "2", "sound": clip, "pause": 0}]})
        self.runner().one()
        output = self.fake.done["m"]
        self.assertEqual(self.fake.files["m"]["play"][0], "audio/mp4")
        self.assertAlmostEqual(output["starts"][1], output["starts"][0] + (output["seconds"] - 0.25) / 2 + 0.25,
                               delta=0.01)
        self.assertEqual(sum(1 for m, p in self.fake.calls if m == "GET"), 1)  # fetched once

    def test_a_feeling_keeps_the_voice_of_the_speaker(self):
        for task, mood in (("s", "sad"), ("a", "angry"), ("f", "afraid")):
            self.fake.add_task(task, "clip", {"language": "de", "description": "A man.", "mood": mood,
                                              "text": "Hallo", "seeds": [1]})
        voices = Voices()
        runner = self.runner(voices)
        for _ in range(3):
            runner.one()
        self.assertEqual(len(voices.calls), 3)
        for _, _, instruct in voices.calls:
            self.assertTrue(instruct.endswith("at the speaker's own natural pitch."), instruct)

    def test_bad_input_fails_the_task(self):
        self.fake.add_task("b", "clip", {"language": "de"})
        self.fake.add_task("h", "mix", {"items": [{"id": "1", "sound": "../x", "pause": 0}]})
        runner = self.runner()
        runner.one()
        runner.one()
        self.assertEqual((self.fake.failed["b"]["code"], self.fake.failed["h"]["code"]), ("bad_input", "bad_input"))

    def test_alive_and_a_dropped_task(self):
        class Slow(Voices):
            def design(inner, *args):
                self.fake.gone.add("c")  # no longer wanted while it is being made
                self.assertTrue(runner.lease.dropped.wait(5))
                return super().design(*args)

        self.fake.add_task("c", "clip", {"language": "de", "description": "A man.", "mood": "calm",
                                         "text": "Hallo", "seeds": [1, 2]})
        runner = self.runner(Slow(), alive=0.02)
        runner.one()
        self.assertIn(("POST", "/api/worker/v1/tasks/c/alive"), self.fake.calls)
        self.assertEqual((self.fake.done, self.fake.failed, self.fake.files), ({}, {}, {}))

    def test_stop_leaves_the_task_alone(self):
        self.fake.add_task("c", "clip", {"language": "de", "description": "A.", "mood": "calm",
                                         "text": "Hallo", "seeds": [1]})

        class Stops(Voices):
            def design(inner, *args):
                self.stop.set()
                return super().design(*args)

        runner = self.runner(Stops())
        runner.run()  # comes back by itself
        self.assertEqual((self.fake.done, self.fake.failed), ({}, {}))

    def test_little_memory_takes_no_task(self):
        self.fake.add_task("c", "clip", {})
        runner = self.runner()
        runner.card.room = False
        self.assertFalse(runner.one())
        self.assertFalse([path for _, path in self.fake.calls if path.endswith("/take")])


if __name__ == "__main__":
    unittest.main()
