# The worker

The part of Novel Studio that makes the sound and translates. It runs on a PC with an NVIDIA graphics card, asks the app for work and
sends the results back. The app never calls it, so the PC needs no open port; while it is off, the tasks wait.
The contract with the app is in [PIPELINE.md](PIPELINE.md), "The worker".

| Task | What happens | Model |
|---|---|---|
| `translate` | a batch of lines in the story's language ([PIPELINE.md](PIPELINE.md) "0. Translate") | TranslateGemma in Ollama |
| `clip` | a voice from a description, one clip per seed, measured and checked | Qwen3-TTS VoiceDesign, Whisper |
| `speak` | sentences in the voice of a clip, checked word by word, up to 2 more tries | Qwen3-TTS Base, Whisper |
| `mix` | every sound equally loud, the pauses between, one M4B (AAC-LC, genre `Hörspiel`) | none |

## The normal way: the program

On a Windows PC the speaking program sets the worker up and runs it: one file, one click to connect
([PROGRAM.md](PROGRAM.md)). Nothing below is needed for that.

The program gets the models with `fetch.py` (standard library only) before the worker starts: up to 4 connections,
large files in ranges of 32 MB, small ones side by side. A break goes on where it was (`<file>.part` and
`<file>.part.map`), and every file is checked by SHA-256 before it gets its name.

## Set up by hand (for developers)

Needs: Python 3.12, an NVIDIA card with about 9 GB free for the models (less works, slower), 6 GB of free main memory for the first model (4 GB later), about 11 GB of disk
for the models.

```
python -m venv .venv
.venv/Scripts/pip install -r worker/requirements.txt --extra-index-url https://download.pytorch.org/whl/cu128
```

(`.venv/bin/pip` on Linux. The worker was run on Windows only.)

The models are fetched from Hugging Face when first needed (`Qwen/Qwen3-TTS-12Hz-1.7B-VoiceDesign` and `-Base`, 4.5 GB
each, `openai/whisper-large-v3-turbo`, 1.6 GB). They lie in the Hugging Face folder of the user; put them elsewhere with
the variable `HF_HOME` or `--models <folder>`.

A warning that SoX cannot be found is harmless; the worker does not use it.

## Start

The app hands out no key to copy any more: a key comes only from connecting (the program does that). For work on the
worker, set the two variables with a key of a test app and start:

| Variable | |
|---|---|
| `NOVEL_STUDIO_URL` | the address of the app, for example `https://studio.example.com` |
| `NOVEL_STUDIO_KEY` | the key; never put it into a file of the repository or a command line |

```
python worker/main.py
```

Ctrl+C stops after the current step (twice: at once). A task that was not finished is given out again when its lease
ends.

| Option | Default | |
|---|---|---|
| `--name` | `worker` | the name the app sees: `a-z`, `0-9`, `-` |
| `--models` | | folder of the models (sets `HF_HOME`) |
| `--cache` | the system's temporary folder | fetched clips and sounds; may be deleted any time |
| `--poll` | 5 | seconds between two asks when there is nothing to do |
| `--idle-minutes` | 5 | a model is let go after this time without work |
| `--min-free-gb` | 1.5 | main memory in GB that stays free for everything else (see below) |
| `--events` | off | one JSON line per change on standard output, and the state is told to the app (the program uses it) |

## How it behaves on a shared PC

- It runs at low priority.
- One voice model is on the card at a time (VoiceDesign or Base); the listener (Whisper) stays beside it, so tasks of
  one kind follow each other without a load. A load takes 10 to 35 s, minutes when main memory is short.
- When the card is too full for both, they take turns (a `clip` or `speak` task then loads twice) until the worker has
  been idle and let go of everything.
- Main memory: nothing is loaded that would take the free memory under `--min-free-gb`. A load is counted at its peak:
  VoiceDesign 2.0 GB, Base 2.5 GB, the listener 0.7 GB, and 1.8 GB once for the libraries. Until it fits, the worker
  waits (and keeps the task). When only the listener does not fit beside the voice model, they take turns after 30 s.
- While it works it looks every second: 0.5 GB under the floor for 3 seconds, and it finishes the step, lets the
  models go, waits and goes on with the same task.
- While a model is read, the worker keeps handing its pages of the file back to Windows (`EmptyWorkingSet`), and the
  listener is read straight to the card. Without this a load took 1.5 to 3.7 GB of main memory at its peak.
- A full card halves the group of sentences; only one sentence that does not fit fails the task.
- A text gets a limit for the length of the answer (7 letters a second plus 5 seconds), so a model that does not stop
  is stopped; such a clip is marked `cut`.

## Measured

Two runs on 2026-12-22 (RTX 5070 Ti, processor and memory busy with other work) with the same made-up scene: four
sentences, three clip tasks with 4 seeds each. All words were heard right in both.

| | taking turns | listener beside |
|---|---|---|
| model loads | 8 | 3 |
| three clip tasks (waiting for memory included) | 1429 s | 1222 s |
| the second and third clip task | 640 s, 147 s | 127 s, 89 s |
| speak, 4 sentences | 74 s | 89 s |
| mix | 4 s | 3 s |
| most graphics memory held for the models | 6.6 GB | 7.8 GB |

The times vary a lot with the load of the PC: one clip of 4 to 8 s took 20 to 90 s to make.

Main memory of the worker before and after the changes above (the runs differ in size and in what else ran):

| | before | after (2 clips x 2 seeds, 2 lines) |
|---|---|---|
| most in use by the worker | 5.4 GB | 1.3 GB |
| least free on the PC | 0.06 GB | 1.2 GB |

The 1.2 GB was during the load of Base, which was then counted with 1.5 GB; it is counted with 2.5 GB since. The
libraries keep about 1.8 GB while the worker runs; a loaded model keeps next to nothing (it lies on the card);
generating takes about 1.1 GB.

A whole chapter (2026-12-22, the same PC, 3,000 characters, 4 figures and the narrator, 195 s of audio): 29 minutes
from the button to the play, 3 of them waiting for main memory; 29 voice clips 13.6 minutes, 69 sentences (14 further
tries) 12 minutes, mix 8 s. The worker held up to 11.3 GB of graphics memory (15.4 GB of the card with what else ran).

## Translating

Only when Ollama and a model are on the PC; the worker never downloads anything. It speaks to Ollama over `127.0.0.1` only (standard library, `translator.py`).

- A running Ollama on port 11434 is used as it is. Else the installed one (`%LOCALAPPDATA%\Programs\Ollama\ollama.exe serve`) is started on a free port of its own, without a window, with the person's `OLLAMA_MODELS` and `OLLAMA_NOPRUNE=1`. Only what the worker started is ended: after the last translation, and when the worker stops (in the program its job object ends it even when the worker is killed).
- The model is `translategemma:12b`, else `translategemma:4b` (also on a card with less than 11 GB, when both are there). The 27b does not fit.
- The kind `translate` is asked for only when all that is there; it is looked for once a minute, not at every ask.
- Room: 2 GB of free main memory (the gate for the voices does not stop a translation) and the card memory of the model. Before a translation the voice models leave the card; after the last one the translation model does (`keep_alive` 0, else after 20 s).
- One user message per batch, temperature 0, `num_ctx` 8192, the lines as `[n] text`. A line the answer lacks, or leaves in the other script, is asked once more alone.
- "alive", stop, pause and "games go first" work during a question: the connection is cut and Ollama stops.

## Choices the contract leaves open

- The key is sent as `Authorization: Bearer <key>`.
- The mood becomes a fixed English sentence after the description of the voice (`MOODS` in `worker/tasks.py`).
- A retry of a sentence uses the seed plus 1, then plus 2.
- `pause` is the silence after its item; none follows the last one. The silent ends of every sound are cut first, so
  that the pauses are as the app says.

## Tests

```
python -m unittest discover worker/tests          # without the graphics card, against a stand-in door
python worker/tests/probe.py <output folder>      # one real run with a made-up scene
```
