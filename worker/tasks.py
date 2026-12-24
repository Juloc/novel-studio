"""What the kinds of task do. The door, the voices, the listener and the translator are handed in."""
import os
import re
from pathlib import Path

import measures
import mixer
import words
from errors import BadInput, OutOfCardMemory

GROUP = 5  # sentences in one call; more did not fit the card
MORE_TRIES = 2
TOKENS_PER_SECOND = 12.5  # of the Qwen3-TTS codec
LANGUAGES = ("de", "en", "ja", "zh", "ko", "fr", "it", "es", "pt", "ru")
# without the words on pitch a feeling made another person of the voice
OWN_PITCH = ", at the speaker's own natural pitch."
MOODS = {
    "calm": "Calm and even.",
    "glad": "Quietly glad and warm, understated, at a natural medium pitch.",
    "sad": "Sad and subdued, slow and soft" + OWN_PITCH,
    "angry": "Angry and forceful, tense" + OWN_PITCH,
    "afraid": "Afraid, tense and unsteady, breathing quickly" + OWN_PITCH,
    "whisper": "Whispering very quietly, breathy, secretive.",
}
SAFE = re.compile(r"[A-Za-z0-9_-]{1,128}\Z")


def max_tokens(text):
    """The longest answer a text may need: a slow voice says 7 letters a second, plus 5 seconds."""
    return min(2048, int((len(text) / 7 + 5) * TOKENS_PER_SECOND))


def _text(value, name):
    if not isinstance(value, str) or not value.strip():
        raise BadInput(f"{name} is missing")
    return value


def _language(inp):
    language = inp.get("language", "de")
    if language not in LANGUAGES:
        raise BadInput("unknown language")
    return language


def _safe(value, name):
    value = str(value)
    if not SAFE.match(value):
        raise BadInput(f"{name} has characters that are not allowed")
    return value


class Work:
    def __init__(self, door, voices, listener, cache, check, log, translator=None):
        self.door, self.voices, self.listener = door, voices, listener
        self.translator = translator
        self.cache = Path(cache)
        self.check = check  # raises when the task is dropped or the worker stops
        self.log = log

    def run(self, task):
        kind = {"translate": self.translate, "clip": self.clip, "speak": self.speak, "mix": self.mix}.get(task.get("kind"))
        if kind is None:
            raise BadInput("unknown kind of task")
        try:
            return kind(task["id"], task["input"])
        except (KeyError, TypeError, AttributeError) as e:
            raise BadInput(f"the input does not fit the contract ({type(e).__name__})") from e

    def translate(self, task_id, inp):
        source, target = _language({"language": inp["source"]}), _language({"language": inp["target"]})
        lines = [(int(raw["n"]), _text(raw["text"], "text")) for raw in inp["lines"]]
        if not lines:
            raise BadInput("nothing to translate")
        if self.translator is None:
            raise BadInput("this worker does not translate")
        made = self.translator.translate(source, target, lines, self.check)
        return {"lines": [{"n": n, "text": text} for n, text in made]}

    def sound(self, sound_hash):
        """The file of a sound, fetched once."""
        path = self.cache / (_safe(sound_hash, "hash") + ".flac")
        if not path.exists():
            data = self.door.sound(sound_hash)
            self.cache.mkdir(parents=True, exist_ok=True)
            part = path.with_suffix(".part")
            part.write_bytes(data)
            os.replace(part, path)
        return path

    def put(self, task_id, name, data, content_type="audio/flac"):
        self.check()
        self.door.put(task_id, name, data, content_type)

    def clip(self, task_id, inp):
        language = _language(inp)
        text = _text(inp["text"], "text")
        mood = inp.get("mood", "calm")
        if mood not in MOODS:
            raise BadInput("unknown mood")
        instruct = _text(inp["description"], "description").strip() + " " + MOODS[mood]
        seeds = [int(s) for s in inp["seeds"]]
        limit = max_tokens(text)
        made = []
        for seed in seeds:
            self.check()
            made.append((seed, *self.voices.design(instruct, text, language, seed, limit)))
            self.log(f"clip seed {seed}: {len(made[-1][1]) / made[-1][2]:.1f} s")
        clips = []
        for seed, x, sr in made:
            self.check()
            heard = self.listener.hear(x, sr, language)
            clip = {"seed": seed, "file": f"clip-{seed}", "seconds": round(len(x) / sr, 2),
                    "pitch": measures.pitch(x, sr), "cut": measures.cut_off(x, sr, limit / TOKENS_PER_SECOND),
                    "words": words.share(text, heard, language=language)}
            self.put(task_id, clip["file"], mixer.flac(x, sr))
            clips.append(clip)
        return {"clips": clips}

    def _speak_group(self, group, language, seed):
        """One call for the group; a full card halves it instead of failing."""
        self.check()
        try:
            limit = max(max_tokens(line["text"]) for line in group)
            wavs, sr = self.voices.clone(
                [(line["text"], line["clip"], line["path"], line["clipText"]) for line in group], language, seed, limit)
            return [(w, sr) for w in wavs]
        except OutOfCardMemory:
            if len(group) == 1:
                raise
            half = len(group) // 2
            self.log(f"the card is full with {len(group)} lines, trying {half} and {len(group) - half}")
            return (self._speak_group(group[:half], language, seed)
                    + self._speak_group(group[half:], language, seed))

    def speak(self, task_id, inp):
        language = _language(inp)
        names = [str(n) for n in inp.get("names", [])]
        lines = []
        for raw in inp["lines"]:
            lines.append({"id": _safe(raw["id"], "id"), "text": _text(raw["text"], "text"), "clip": str(raw["clip"]),
                          "clipText": _text(raw["clipText"], "clipText"), "seed": int(raw["seed"])})
        for line in lines:
            line["path"] = self.sound(line["clip"])
        best, tries = {}, {}
        open_lines = lines
        for attempt in range(1 + MORE_TRIES):
            seeds = {}
            for line in open_lines:
                seeds.setdefault(line["seed"] + attempt, []).append(line)
            made = []
            for seed, same in seeds.items():
                for start in range(0, len(same), GROUP):
                    group = same[start:start + GROUP]
                    made += zip(group, self._speak_group(group, language, seed))
            wrong = []
            for line, (x, sr) in made:
                self.check()
                heard = self.listener.hear(x, sr, language)
                right = words.share(line["text"], heard, names, language)
                cut = measures.cut_off(x, sr, max_tokens(line["text"]) / TOKENS_PER_SECOND)
                key = line["id"]
                tries[key] = attempt + 1
                if key not in best or (right, not cut) > best[key]["score"]:
                    best[key] = {"score": (right, not cut), "x": x, "sr": sr, "heard": heard, "words": right}
                if right < 1.0 or cut:
                    wrong.append(line)
            self.log(f"try {attempt + 1}: {len(made) - len(wrong)} of {len(made)} lines right")
            open_lines = wrong
            if not open_lines:
                break
        out = []
        for line in lines:
            got = best[line["id"]]
            name = "line-" + line["id"]
            self.put(task_id, name, mixer.flac(got["x"], got["sr"]))
            out.append({"id": line["id"], "file": name, "seconds": round(len(got["x"]) / got["sr"], 2),
                        "words": got["words"], "heard": got["heard"], "tries": tries[line["id"]]})
        return {"lines": out}

    def mix(self, task_id, inp):
        if not inp["items"]:
            raise BadInput("nothing to mix")
        sounds = []
        for item in inp["items"]:
            self.check()
            x, sr = mixer.read_flac(self.sound(item["sound"]).read_bytes())
            sounds.append((mixer.prepare(x, sr), int(item.get("pause", 0))))
        whole, starts = mixer.join(sounds)
        data = mixer.m4b(whole, str(inp.get("title", "")), str(inp.get("album", "")), inp.get("track", 1))
        self.put(task_id, "play", data, "audio/mp4")
        return {"file": "play", "seconds": round(len(whole) / mixer.RATE, 2), "starts": starts}
