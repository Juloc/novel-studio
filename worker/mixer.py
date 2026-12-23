"""The audio play: every sound equally loud and without clipping, the pauses between, written as M4B."""
import io
import os
import subprocess
import tempfile

import numpy as np
import soundfile as sf
import soxr

import measures

RATE = 48000
LOUDNESS = -20.0  # dB of the speaking parts
CEILING = 0.89  # about -1 dB, room for the AAC encoder
MAX_GAIN_DB = 24.0
MARGIN = 0.04  # seconds kept around the speech when the silence of a sound is trimmed
BITRATE = "96k"


def read_flac(data):
    x, sr = sf.read(io.BytesIO(data), dtype="float32", always_2d=True)
    return x.mean(axis=1), sr


def flac(x, sr):
    out = io.BytesIO()
    sf.write(out, np.clip(x, -1.0, 1.0), sr, format="FLAC", subtype="PCM_16")
    return out.getvalue()


def limit(x, sr, ceiling=CEILING):
    """Turns down only the places that would go over the ceiling, with a soft way in and out."""
    over = np.abs(x) > ceiling
    if not over.any():
        return x
    block = max(1, int(sr * 0.005))
    count = -(-len(x) // block)
    peaks = np.abs(np.pad(x, (0, count * block - len(x)))).reshape(count, block).max(axis=1)
    gain = np.minimum(1.0, ceiling / np.maximum(peaks, 1e-9))
    low = gain.copy()
    for shift in (1, 2):  # the neighbours go down too, so that the ramp is finished at the peak
        low[shift:] = np.minimum(low[shift:], gain[:-shift])
        low[:-shift] = np.minimum(low[:-shift], gain[shift:])
    curve = np.interp(np.arange(len(x)), (np.arange(count) + 0.5) * block, low)
    return np.clip(x * curve, -ceiling, ceiling).astype(np.float32)


def level(x, sr, target=LOUDNESS):
    now = measures.speech_db(x, sr)
    if now <= -90:
        return x
    gain = 10 ** (min(target - now, MAX_GAIN_DB) / 20)
    return limit(x * gain, sr).astype(np.float32)


def prepare(x, sr):
    """One sound at 48 kHz, its silent ends cut to a small margin, levelled."""
    if sr != RATE:
        x = soxr.resample(x, sr, RATE)
    lead, tail = measures.silence(x, RATE)
    start = int(max(0.0, lead - MARGIN) * RATE)
    end = len(x) - int(max(0.0, tail - MARGIN) * RATE)
    x = level(np.asarray(x[start:end] if end > start else x[:0], dtype=np.float32), RATE)
    fade = min(int(RATE * 0.008), len(x) // 2)
    if fade:
        ramp = np.linspace(0.0, 1.0, fade, dtype=np.float32)
        x = x.copy()
        x[:fade] *= ramp
        x[-fade:] *= ramp[::-1]
    return x


def join(sounds):
    """sounds: [(samples at 48 kHz, pause after it in ms)]. Returns the whole and the start of every sound."""
    parts, starts, position = [], [], 0
    for index, (x, pause) in enumerate(sounds):
        starts.append(round(position / RATE, 3))
        parts.append(x)
        position += len(x)
        if index < len(sounds) - 1:  # no silence after the last one
            gap = int(RATE * max(0, pause) / 1000)
            parts.append(np.zeros(gap, dtype=np.float32))
            position += gap
    return (np.concatenate(parts) if parts else np.zeros(0, dtype=np.float32)), starts


def m4b(x, title, album, track, genre="Hörspiel"):
    """AAC-LC, 48 kHz, one channel, the index in front."""
    import imageio_ffmpeg
    with tempfile.TemporaryDirectory() as folder:
        target = os.path.join(folder, "play.m4b")
        tags = []
        for name, value in (("title", title), ("album", album), ("track", track), ("genre", genre)):
            tags += ["-metadata", f"{name}={value}".replace("\x00", "")]
        command = [imageio_ffmpeg.get_ffmpeg_exe(), "-v", "error", "-y", "-f", "f32le", "-ac", "1", "-ar", str(RATE),
                   "-i", "-", "-c:a", "aac", "-profile:a", "aac_low", "-b:a", BITRATE, "-movflags", "+faststart",
                   *tags, "-f", "ipod", target]
        done = subprocess.run(command, input=np.asarray(x, dtype="<f4").tobytes(), capture_output=True)
        if done.returncode:
            raise RuntimeError("ffmpeg: " + done.stderr.decode("utf-8", "replace")[-500:])
        with open(target, "rb") as f:
            return f.read()
