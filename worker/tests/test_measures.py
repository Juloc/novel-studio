import unittest

import numpy as np

from helpers import tone
import measures

SR = 24000


class Measures(unittest.TestCase):
    def test_pitch(self):
        for hz in (90, 140, 220, 350):
            self.assertAlmostEqual(measures.pitch(tone(hz, 1.0), SR), hz, delta=hz * 0.02)
        self.assertEqual(measures.pitch(np.zeros(SR, np.float32), SR), 0.0)
        noise = np.random.default_rng(1).normal(0, 0.1, SR).astype(np.float32)
        self.assertEqual(measures.pitch(noise, SR), 0.0)

    def test_silence_at_both_ends(self):
        lead, tail = measures.silence(tone(150, 1.0, lead=0.3, tail=0.5, fade=0.01), SR)
        self.assertAlmostEqual(lead, 0.3, delta=0.03)
        self.assertAlmostEqual(tail, 0.5, delta=0.03)

    def test_cut_off(self):
        whole = tone(150, 1.0, tail=0.2)
        self.assertFalse(measures.cut_off(whole, SR))
        self.assertTrue(measures.cut_off(tone(150, 1.0, fade=0.0), SR))  # stops in the middle of the tone
        self.assertTrue(measures.cut_off(whole, SR, limit_seconds=1.2))  # as long as the limit
        self.assertFalse(measures.cut_off(np.zeros(SR, np.float32), SR))


if __name__ == "__main__":
    unittest.main()
