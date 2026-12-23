"""Numbers about a sound (one channel, float): median pitch, cut off, silence at both ends, speech loudness."""
import numpy as np

FRAME = 0.02


def frames_db(x, sr, frame=FRAME):
    n = max(1, int(sr * frame))
    k = len(x) // n
    if k == 0:
        return np.zeros(0)
    return 20 * np.log10(np.sqrt((np.asarray(x[:k * n], dtype=np.float64).reshape(k, n) ** 2).mean(1)) + 1e-9)


def speech_db(x, sr):
    """Loudness of the speaking parts only, so that pauses do not count; -90 for silence."""
    d = frames_db(x, sr)
    if not len(d) or d.max() < -70:
        return -90.0
    d = d[d > max(-60.0, d.max() - 30)]
    return float(10 * np.log10(np.mean(10 ** (d / 10))))


def silence(x, sr):
    """Seconds of silence at the start and at the end (40 dB under the loudest part)."""
    d = frames_db(x, sr, 0.01)
    if not len(d) or d.max() < -70:
        return len(x) / sr, 0.0
    loud = np.flatnonzero(d > d.max() - 40)
    return float(loud[0] * 0.01), float(max(0.0, len(x) / sr - (loud[-1] + 1) * 0.01))


def cut_off(x, sr, limit_seconds=None):
    """True when the sound ended in the middle of speaking or ran into the limit of its length."""
    seconds = len(x) / sr
    if limit_seconds and seconds >= limit_seconds * 0.97:
        return True
    tail = frames_db(x[-int(sr * 0.03):], sr, 0.03)
    level = speech_db(x, sr)
    return bool(len(tail) and level > -90 and tail[-1] > level - 12)


def pitch(x, sr, low=60.0, high=500.0):
    """Median pitch of the voiced parts in Hz (autocorrelation); 0.0 when nothing is voiced."""
    x = np.asarray(x, dtype=np.float64)
    size, hop = int(sr * 0.04), int(sr * 0.01)
    first, last = int(sr / high), int(np.ceil(sr / low))
    level = speech_db(x, sr)
    found = []
    nfft = 1 << int(np.ceil(np.log2(2 * size)))
    for start in range(0, len(x) - size + 1, hop):
        frame = x[start:start + size]
        frame = frame - frame.mean()
        energy = float(np.dot(frame, frame))
        if energy <= 0 or 10 * np.log10(energy / size + 1e-18) < level - 20:
            continue
        spectrum = np.fft.rfft(frame, nfft)
        r = np.fft.irfft(spectrum * np.conj(spectrum), nfft)[:last + 2]
        # normalised by the energy of the two overlapping parts, so long lags are not punished
        square = np.concatenate([[0.0], np.cumsum(frame ** 2)])
        lags = np.arange(len(r))
        norm = np.sqrt(square[size - lags] * (square[size] - square[lags])) + 1e-12
        r = r / norm
        area = r[first:last + 1]
        best = float(area.max())
        if best < 0.5:
            continue
        inner = np.flatnonzero((area >= 0.9 * best) & (area >= r[first - 1:last]) & (area >= r[first + 1:last + 2]))
        if not len(inner):
            continue
        lag = first + int(inner[0])
        a, b, c = r[lag - 1], r[lag], r[lag + 1]
        shift = 0.5 * (a - c) / (a - 2 * b + c) if a - 2 * b + c else 0.0
        found.append(sr / (lag + shift))
    return round(float(np.median(found)), 1) if found else 0.0
