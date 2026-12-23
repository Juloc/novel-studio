"""What stays on the card, both ways, with made-up models."""
import unittest

import helpers  # noqa: F401
import models
from errors import OutOfCardMemory
from models import BASE, DESIGN, LISTEN, Card


class Full(Exception):
    pass


class FakeCard(Card):
    """Holds at most `room` models on the card; main memory is `memory` GB less what the other programs take."""

    def __init__(self, room=2, memory=100.0, held=0.0):
        super().__init__(lambda message: None, self._waited, floor=1.5, free=self._free)
        self.room, self.memory_gb, self.held = room, memory, held  # held: main memory a loaded model keeps
        self.loads, self.waits, self.others = [], 0, []

    def _free(self):
        return self.memory_gb - self.held * len(self.loaded)

    def _waited(self, seconds):
        self.waits += 1
        if self.others:
            self.memory_gb = self.others.pop(0)

    def _libraries(self):
        pass

    def _load(self, name):
        if len(self.loaded) >= self.room:
            raise Full()
        self.loads.append(name)
        return name

    def _full(self, kind):
        return kind is Full

    def clear(self):
        pass

    def peak_gb(self):
        return 0.0


def clip_task(card, voice=DESIGN):
    card.use(voice, lambda model: model)
    card.use(LISTEN, lambda model: model)


class Beside(unittest.TestCase):
    def test_the_listener_stays_and_voice_models_take_turns(self):
        card = FakeCard()
        clip_task(card)
        clip_task(card)
        self.assertEqual(card.loads, [DESIGN, LISTEN])
        clip_task(card, BASE)
        self.assertEqual(card.loads, [DESIGN, LISTEN, BASE])
        self.assertEqual(sorted(card.loaded), sorted([BASE, LISTEN]))

    def test_no_room_to_load_both(self):
        card = FakeCard(room=1)
        clip_task(card)
        clip_task(card)
        self.assertEqual(card.loads, [DESIGN, LISTEN, DESIGN, LISTEN])
        self.assertEqual((list(card.loaded), card.beside), ([LISTEN], False))

    def test_full_while_listening(self):
        card, heard = FakeCard(), []

        def listen(model):
            heard.append(sorted(card.loaded))
            if len(card.loaded) > 1:
                raise Full()
            return "ok"

        card.use(DESIGN, lambda model: model)
        self.assertEqual(card.use(LISTEN, listen), "ok")
        self.assertEqual(heard, [sorted([DESIGN, LISTEN]), [LISTEN]])
        card.use(DESIGN, lambda model: model)
        self.assertEqual(list(card.loaded), [DESIGN])  # the mode stays
        card.rest()
        self.assertEqual((card.loaded, card.beside), ({}, True))

    def test_full_with_one_model_is_passed_on(self):
        def full(model):
            raise Full()

        card = FakeCard()
        self.assertRaises(OutOfCardMemory, card.use, BASE, full)  # the caller makes the group smaller
        self.assertRaises(OutOfCardMemory, FakeCard(room=0).get, BASE)


class MainMemory(unittest.TestCase):
    def need(self, name):
        return 1.5 + models.NEEDS[name] + models.LIBRARIES

    def test_nothing_is_loaded_that_would_take_the_floor(self):
        card = FakeCard(memory=self.need(BASE) - 0.1)
        card.others = [2.0, self.need(BASE)]
        card.get(BASE)
        self.assertEqual((card.waits, card.loads), (2, [BASE]))

    def test_listener_does_not_fit_beside_they_take_turns(self):
        card = FakeCard(memory=self.need(DESIGN) + 0.1, held=self.need(DESIGN))
        clip_task(card)
        self.assertEqual((card.loads, list(card.loaded), card.beside), ([DESIGN, LISTEN], [LISTEN], False))
        self.assertEqual(card.waits, models.PATIENCE)

    def test_listener_fits_after_a_short_wait(self):
        card = FakeCard(memory=self.need(DESIGN) + 0.1, held=self.need(DESIGN))
        card.use(DESIGN, lambda model: model)
        card.others = [100.0]
        card.use(LISTEN, lambda model: model)
        self.assertEqual(sorted(card.loaded), sorted([DESIGN, LISTEN]))

    def test_guard_lets_go_after_the_step_and_goes_on(self):
        card = FakeCard()
        card.use(LISTEN, lambda model: model)

        def step(model):
            card.memory_gb = 0.8
            card.watch(10.0)
            card.watch(12.0)
            self.assertFalse(card.squeezed)  # not yet 3 seconds
            card.watch(13.5)
            card.others = [50.0]
            return "made"

        self.assertEqual(card.use(DESIGN, step), "made")
        self.assertEqual((card.loaded, card.squeezed, card.beside), ({}, False, True))
        card.use(LISTEN, lambda model: model)  # waits for room, then goes on
        self.assertEqual((card.waits, card.loads), (1, [LISTEN, DESIGN, LISTEN]))

    def test_a_short_dip_does_nothing(self):
        card = FakeCard(memory=0.8)
        card.loaded = {LISTEN: object()}
        card.watch(1.0)
        card.memory_gb = 3.0
        card.watch(2.0)
        card.memory_gb = 0.8
        card.watch(5.0)
        self.assertFalse(card.squeezed)

    def test_with_nothing_loaded_the_guard_is_silent(self):
        card = FakeCard(memory=0.3)
        card.watch(1.0)
        card.watch(9.0)
        self.assertFalse(card.squeezed)


if __name__ == "__main__":
    unittest.main()
