"""The models on the graphics card, one at a time. torch is only imported when a model is needed."""
import gc
import time

import numpy as np

import machine
from errors import OutOfCardMemory

DESIGN = "Qwen/Qwen3-TTS-12Hz-1.7B-VoiceDesign"
BASE = "Qwen/Qwen3-TTS-12Hz-1.7B-Base"
LISTEN = "openai/whisper-large-v3-turbo"
LANGUAGES = {"de": "German", "en": "English", "ja": "Japanese", "zh": "Chinese", "ko": "Korean",
             "fr": "French", "it": "Italian", "es": "Spanish", "pt": "Portuguese", "ru": "Russian"}
CARD_SHARE = 0.85  # above this the card is "full"; without a limit Windows swaps into main memory and crawls

# Main memory in GB (measured, docs/WORKER.md): what a load takes at its peak, never less than what generating with
# the model takes; and what the libraries take when they are first imported.
NEEDS = {DESIGN: 2.0, BASE: 2.5, LISTEN: 0.7}
LIBRARIES = 1.8
FLOOR = 1.5  # free main memory that stays for everything else
GUARD = 0.5  # this far under the floor, for GUARD_SECONDS, the models are let go
GUARD_SECONDS = 3.0
PATIENCE = 3  # waits of 10 s for room beside another model before the two take turns


def _torch():
    import torch
    return torch


def leave_tokenizers():
    """transformers 4.57 looks up on the internet whether a tokenizer is one of Mistral's, to repair it. Offline that ends
    the load; and from a folder it "repairs" the one of Qwen3-TTS, which then reads text differently and speaks differently.
    None of the models here is Mistral's, so the tokenizers stay as they are."""
    from transformers import PreTrainedTokenizerBase
    if hasattr(PreTrainedTokenizerBase, "_patch_mistral_regex"):
        PreTrainedTokenizerBase._patch_mistral_regex = classmethod(lambda cls, tokenizer, *args, **kwargs: tokenizer)


class Card:
    """What is on the card: one voice model (VoiceDesign or Base) and, beside it, the listener. When the card is too
    full for both, they take turns until the worker is idle and lets go of everything."""

    def __init__(self, log, wait, floor=FLOOR, free=machine.free_gb):
        self.log, self.wait, self.floor, self.free = log, wait, floor, free
        self.loaded = {}  # name -> model
        self.beside = True  # the listener may stay next to a voice model
        self.squeezed = False  # set by the guard: let the models go after this step
        self.used = 0.0
        self.prompts = {}  # clip -> prompt of the copying model
        self._low_since = None
        self._imported = False
        self._limited = False
        self.resumed = lambda: None  # told when a wait for main memory is over
        self.loading = lambda on: None  # told before and after a voice model is loaded
        self.short = None  # (free, needed) in GB of the last wait for main memory

    def need(self, name):
        """The free main memory in GB it takes to load it and keep the floor."""
        return NEEDS[name] + (0.0 if self._imported else LIBRARIES) + self.floor

    def fits(self, name):
        """Whether loading it leaves the floor free."""
        return self.free() >= self.need(name)

    def watch(self, now):
        """Called every second by the guard."""
        if not self.loaded or self.free() >= self.floor - GUARD:  # nothing loaded: nothing to let go
            self._low_since = None
        elif self._low_since is None:
            self._low_since = now
        elif now - self._low_since >= GUARD_SECONDS and not self.squeezed:
            self.squeezed = True
            self.log(f"only {self.free():.1f} GB main memory free, letting the models go after this step")
            machine.trim()

    def relieve(self):
        """Lets everything go because main memory is short; the next get() waits until there is room again."""
        self.squeezed = False
        self._low_since = None
        self.drop()
        machine.trim()

    def get(self, name):
        """The model, loaded if needed. `wait` raises when the task is dropped or the worker stops."""
        self.used = time.monotonic()
        if self.squeezed:
            self.relieve()
        if name in self.loaded:
            return self.loaded[name]
        for other in list(self.loaded):
            # two voice models are never on the card together; the listener only while there is room
            if not self.beside or LISTEN not in (name, other):
                self._unload(other)
        if not self._room(name):
            self._take_turns("main memory")
            return self.get(name)
        voice = name != LISTEN
        if voice:
            self.loading(True)
        try:
            self._libraries()
            self._imported = True
            with self.memory(), machine.trimming():
                model = self._load(name)
        except OutOfCardMemory:
            if not self.loaded:
                raise
            model = None
        finally:
            if voice:
                self.loading(False)
        if model is None:
            self._take_turns("the card")
            return self.get(name)
        self.loaded[name] = model
        self.used = time.monotonic()
        return model

    def _room(self, name):
        """Waits until the load fits. False: the listener does not fit beside the voice model for long."""
        waits = 0
        while not self.fits(name):
            if name == LISTEN and self.loaded and waits >= PATIENCE:
                return False
            if waits == 0:
                self.log(f"waiting for main memory, {self.free():.1f} GB free")
            waits += 1
            self.short = (self.free(), self.need(name))
            self.wait(10)
        if waits:
            self.resumed()
        return True

    def use(self, name, run):
        """run(model). A full card with two models on it: they take turns from now on, and it is run again."""
        model = self.get(name)
        try:
            with self.memory():
                result = run(model)
        except OutOfCardMemory:
            if len(self.loaded) < 2:
                raise
        else:
            model = None  # or it could not be let go
            if self.squeezed:
                self.relieve()
            return result
        model = None
        self._take_turns("the card")
        model = self.get(name)
        with self.memory():
            return run(model)

    def _take_turns(self, short):
        self.log(f"{short} is too full for two models, they take turns until the worker is idle")
        self.beside = False
        self.drop()

    def _libraries(self):
        import torch  # noqa: F401
        import transformers  # noqa: F401
        leave_tokenizers()

    def _load(self, name):
        torch = _torch()
        if not torch.cuda.is_available():
            raise RuntimeError("no graphics card found")
        if not self._limited:
            torch.cuda.set_per_process_memory_fraction(CARD_SHARE)
            self._limited = True
        started = time.monotonic()
        self.log(f"loading {name}, {self.free():.1f} GB main memory free")
        if name == LISTEN:
            from transformers import WhisperForConditionalGeneration, WhisperProcessor
            processor = WhisperProcessor.from_pretrained(name)
            model = (processor, WhisperForConditionalGeneration.from_pretrained(
                name, dtype=torch.float16, low_cpu_mem_usage=True, use_safetensors=True, device_map="cuda:0").eval())
        else:
            from qwen_tts import Qwen3TTSModel
            model = Qwen3TTSModel.from_pretrained(
                name, device_map="cuda:0", dtype=torch.bfloat16, attn_implementation="sdpa")
        self.log(f"loaded in {time.monotonic() - started:.1f} s")
        return model

    def _full(self, kind):
        return issubclass(kind, _torch().cuda.OutOfMemoryError)

    def memory(self):
        """Turns torch's "out of memory" into OutOfCardMemory."""
        card = self

        class Guard:
            def __enter__(self):
                return self

            def __exit__(self, kind, value, trace):
                if kind is None or not card._full(kind):
                    return False
                value.__traceback__ = None  # the frames hold tensors
                card.clear()
                raise OutOfCardMemory() from None

        return Guard()

    def clear(self):
        gc.collect()
        _torch().cuda.empty_cache()

    def peak_gb(self):
        return round(_torch().cuda.max_memory_reserved() / 2**30, 2) if self._limited else 0.0

    def _unload(self, name):
        self.log(f"letting go of {name}, peak graphics memory so far {self.peak_gb()} GB")
        del self.loaded[name]
        if name == BASE:
            self.prompts.clear()
        self.clear()

    def drop(self):
        for name in list(self.loaded):
            self._unload(name)
        machine.trim()

    def rest(self):
        """Idle: lets go of everything and tries again to keep the listener beside."""
        self.drop()
        self.beside = True


class Voices:
    """Qwen3-TTS: a voice from a description, or a copy of a clip."""

    def __init__(self, card):
        self.card = card

    def design(self, instruct, text, language, seed, max_tokens):
        def run(model):
            _torch().manual_seed(seed)
            return model.generate_voice_design(
                text=text, language=LANGUAGES[language], instruct=instruct, max_new_tokens=max_tokens)

        wavs, sr = self.card.use(DESIGN, run)
        return np.asarray(wavs[0], dtype=np.float32), sr

    def clone(self, lines, language, seed, max_tokens):
        """lines: [(text, clip key, clip file, clip text)], spoken in one call."""
        def run(model):
            for _, key, path, clip_text in lines:
                if (key, clip_text) not in self.card.prompts:
                    self.card.prompts[(key, clip_text)] = model.create_voice_clone_prompt(
                        ref_audio=str(path), ref_text=clip_text)[0]
            _torch().manual_seed(seed)
            return model.generate_voice_clone(
                text=[line[0] for line in lines], language=[LANGUAGES[language]] * len(lines),
                voice_clone_prompt=[self.card.prompts[(line[1], line[3])] for line in lines], max_new_tokens=max_tokens)

        wavs, sr = self.card.use(BASE, run)
        return [np.asarray(w, dtype=np.float32) for w in wavs], sr


class Listener:
    """Whisper large-v3-turbo."""

    def __init__(self, card):
        self.card = card

    def hear(self, x, sr, language):
        import soxr
        torch = _torch()
        if sr != 16000:
            x = soxr.resample(x, sr, 16000)
        long = len(x) > 30 * 16000

        def run(both):
            processor, model = both
            inputs = processor(x, sampling_rate=16000, return_tensors="pt", return_attention_mask=True,
                               **({"truncation": False, "padding": "longest"} if long else {}))
            features = inputs.input_features.cuda().half()
            with torch.no_grad():
                out = model.generate(features, attention_mask=inputs.attention_mask.cuda(), language=language,
                                     task="transcribe", num_beams=5, do_sample=False, return_timestamps=long)
            return processor.batch_decode(out, skip_special_tokens=True)[0].strip()

        return self.card.use(LISTEN, run)
