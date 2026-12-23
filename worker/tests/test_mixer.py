import os
import subprocess
import tempfile
import unittest

import numpy as np

from helpers import tone
import measures
import mixer


class Mixer(unittest.TestCase):
    def test_levels_alike_and_never_clips(self):
        quiet, loud = tone(150, 1.0, amplitude=0.02), tone(150, 1.0, amplitude=0.9)
        peaky = tone(150, 1.0, amplitude=0.05)
        peaky[5000] = 0.99
        made = [mixer.prepare(x, 24000) for x in (quiet, loud, peaky)]
        for x in made:
            self.assertLessEqual(float(np.abs(x).max()), mixer.CEILING + 1e-6)
            self.assertAlmostEqual(measures.speech_db(x, mixer.RATE), mixer.LOUDNESS, delta=1.0)

    def test_pauses_and_starts(self):
        one = mixer.prepare(tone(150, 1.0, lead=0.5, tail=0.7), 24000)
        self.assertAlmostEqual(len(one) / mixer.RATE, 1.0 + 2 * mixer.MARGIN, delta=0.05)  # silent ends cut
        whole, starts = mixer.join([(one, 250), (one, 1400), (one, 550)])
        length = len(one) / mixer.RATE
        self.assertEqual(starts[0], 0.0)
        self.assertAlmostEqual(starts[1], length + 0.25, delta=0.002)
        self.assertAlmostEqual(starts[2], 2 * length + 0.25 + 1.4, delta=0.002)
        self.assertAlmostEqual(len(whole) / mixer.RATE, 3 * length + 1.65, delta=0.002)

    def test_m4b_tags_and_index_in_front(self):
        data = mixer.m4b(mixer.prepare(tone(150, 2.0), 24000), "Kapitel 3", "Ein Buch", 3)
        boxes, at = [], 0
        while at + 8 <= len(data):
            size = int.from_bytes(data[at:at + 4], "big")
            boxes.append(data[at + 4:at + 8])
            at += size
        self.assertEqual(boxes[0], b"ftyp")
        self.assertLess(boxes.index(b"moov"), boxes.index(b"mdat"))
        import imageio_ffmpeg
        with tempfile.TemporaryDirectory() as folder:
            path = os.path.join(folder, "a.m4b")
            with open(path, "wb") as f:
                f.write(data)
            seen = subprocess.run([imageio_ffmpeg.get_ffmpeg_exe(), "-hide_banner", "-i", path],
                                  capture_output=True).stderr.decode("utf-8", "replace")
        for part in ("Kapitel 3", "Ein Buch", "Hörspiel", "track", "aac (LC)", "48000 Hz", "mono"):
            self.assertIn(part, seen)


if __name__ == "__main__":
    unittest.main()
