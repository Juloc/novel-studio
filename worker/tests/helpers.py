"""Made sounds for the tests, and the path to the worker's modules."""
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))


def tone(hz, seconds, sr=24000, amplitude=0.3, lead=0.0, tail=0.0, fade=0.05):
    """A voiced sound with overtones, silence around it and a soft end."""
    t = np.arange(int(seconds * sr)) / sr
    x = sum(np.sin(2 * np.pi * hz * k * t) / k for k in (1, 2, 3))
    x = (x / np.abs(x).max() * amplitude).astype(np.float32)
    n = int(fade * sr)
    if n:
        x[:n] *= np.linspace(0, 1, n, dtype=np.float32)
        x[-n:] *= np.linspace(1, 0, n, dtype=np.float32)
    return np.concatenate([np.zeros(int(lead * sr), np.float32), x, np.zeros(int(tail * sr), np.float32)])
