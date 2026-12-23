"""--events: the lines for the speaking program and what the app is told."""
import contextlib
import json
import threading
import time
import unittest

import helpers  # noqa: F401
from door import Door, Offline, Refused
from events import Events
from fake_door import FakeDoor
from models import DESIGN, FLOOR, LIBRARIES, NEEDS, Card as RealCard
from test_loop import Card, LoopCase
import main


class Recorder:
    def __init__(self):
        self.lines = []

    def __call__(self, line, flush):
        self.lines.append(json.loads(line))


class StateDoor:
    def __init__(self, fail=False):
        self.told, self.fail, self.got = [], fail, threading.Event()

    def state(self, name, version, phase):
        self.told.append((name, version, phase))
        self.got.set()
        if self.fail:
            raise Offline("no")


def until(test):
    end = time.monotonic() + 5
    while not test() and time.monotonic() < end:
        time.sleep(0.01)
    return test()


class Lines(unittest.TestCase):
    def test_one_line_per_change_and_the_app_is_told(self):
        door, out = StateDoor(), Recorder()
        events = Events(door, "pc", "1.0", out=out)
        self.addCleanup(events.close)
        events.set("ready")
        events.set("ready")
        self.assertTrue(until(lambda: len(door.told) == 1))
        events.set("working", "clip")
        self.assertTrue(until(lambda: len(door.told) == 2))
        events.set("offline")
        events.close()
        self.assertEqual(out.lines, [{"state": "ready"}, {"state": "working", "kind": "clip"}, {"state": "offline"}])
        self.assertEqual(door.told, [("pc", "1.0", "ready"), ("pc", "1.0", "working")])

    def test_told_again_after_a_while_and_a_failure_does_no_harm(self):
        door = StateDoor(fail=True)
        events = Events(door, "pc", "1.0", again=0.02, out=Recorder())
        self.addCleanup(events.close)
        events.set("ready")
        self.assertTrue(until(lambda: len(door.told) >= 3))

    def test_waiting_for_memory_and_going_on(self):
        out = Recorder()
        free = iter([0.1, 0.1, 100.0, 100.0])
        card = RealCard(lambda m: None, lambda s: events.set("waiting", "clip"), free=lambda: next(free))
        events = Events(StateDoor(), "pc", "1", out=out)
        self.addCleanup(events.close)
        card.resumed = lambda: events.set("working", "clip")
        self.assertTrue(card._room("openai/whisper-large-v3-turbo"))
        self.assertEqual([line["state"] for line in out.lines], ["waiting", "working"])


class Said(unittest.TestCase):
    def test_loading_and_memory_are_lines_of_their_own_and_the_app_hears_only_the_state(self):
        door, out = StateDoor(), Recorder()
        events = Events(door, "pc", "1.0", out=out)
        self.addCleanup(events.close)
        events.set("working", "clip")
        self.assertTrue(until(lambda: len(door.told) == 1))
        events.set("working", "clip", loading=True)
        events.set("working", "clip", loading=True)
        events.set("working", "clip")
        events.set("waiting", "clip", free=1.2, need=5.3)
        self.assertTrue(until(lambda: len(door.told) == 2))
        events.close()
        self.assertEqual(out.lines, [{"state": "working", "kind": "clip"}, {"state": "working", "kind": "clip", "loading": True},
                                     {"state": "working", "kind": "clip"}, {"state": "waiting", "kind": "clip", "free": 1.2, "need": 5.3}])
        self.assertEqual([told[2] for told in door.told], ["working", "waiting"])

    def test_the_card_says_when_a_voice_model_loads_and_what_a_wait_needs(self):
        said, free = [], iter([1.0, 1.0, 1.0, 100.0, 100.0])
        card = RealCard(lambda m: None, lambda s: None, free=lambda: next(free, 100.0))
        card.loading = said.append
        card._libraries = lambda: None
        card._load = lambda name: object()
        card.memory = contextlib.nullcontext
        card.get(DESIGN)
        self.assertEqual(said, [True, False])
        self.assertEqual(card.short, (1.0, NEEDS[DESIGN] + LIBRARIES + FLOOR))


class Loop(LoopCase):
    def run_with_events(self, runner_card=None):
        out = Recorder()
        events = Events(self.door, "worker", "1.0", out=out)
        self.addCleanup(events.close)
        runner = main.Runner(self.door, runner_card or Card(), None, None, self.cache.name, self.stop, events=events)
        return runner, out

    def test_ready_and_the_state_reaches_the_door(self):
        runner, out = self.run_with_events()
        self.assertFalse(runner.one())
        self.assertEqual(out.lines, [{"state": "ready"}])
        self.assertTrue(until(lambda: self.fake.states))
        self.assertEqual(self.fake.states[0], {"name": "worker", "version": "1.0", "phase": "ready"})

    def test_short_memory_is_waiting(self):
        card = Card()
        card.room = False
        runner, out = self.run_with_events(card)
        runner.one()
        self.assertEqual(out.lines, [{"state": "waiting"}])

    def test_short_memory_without_work_is_ready(self):
        self.fake.now = {"current": None, "next": []}
        card = Card()
        card.room = False
        runner, out = self.run_with_events(card)
        self.assertFalse(runner.one())
        self.fake.now = {"current": None, "next": [{"novel": "A", "chapter": "1", "total": 3}]}
        runner.one()
        self.assertEqual(out.lines, [{"state": "ready"}, {"state": "waiting"}])
        self.assertFalse([path for _, path in self.fake.calls if path.endswith("/take")])

    def test_after_a_401_nothing_is_asked_any_more(self):
        self.door = Door(self.fake.url, "wrong", self.stop)
        runner, _ = self.run_with_events()
        with self.assertRaises(Refused):
            runner.one()
        asked = len(self.fake.calls)
        for call in (runner.one, runner.check, lambda: self.door.state("pc", "1", "ready")):
            with self.assertRaises(Refused):
                call()
        self.assertEqual(len(self.fake.calls), asked)


if __name__ == "__main__":
    unittest.main()
