"""One real run on the graphics card against the stand-in door, with a made-up scene (not part of the unit tests).

    python worker/tests/probe.py <output folder> [--small]

Starts worker/main.py with the same Python, hands it the clip, speak and mix tasks the app would, picks a clip per
voice as the app's code would, writes all files and a report.json to the output folder and stops the worker.
--small: two voices with two seeds and two lines. The free main memory is written to free-memory.txt every second;
under 0.8 GB the worker is killed at once. It does not start with less than 5 GB free."""
import json
import os
import secrets
import signal
import subprocess
import sys
import threading
import time
from pathlib import Path

import psutil  # comes with the voice libraries

from fake_door import FakeDoor

VOICES = {
    "erzaehler": ("A middle-aged male audiobook narrator speaking native German. Warm, clear baritone voice, "
                  "measured pace, precise articulation.", 115),
    "mira": ("A young German woman of seventeen, natural conversational tone, medium pitch. Understated, realistic "
             "acting, no exaggeration.", 230),
}
REFERENCE = {
    "calm": "Der Morgen war still, und über den Feldern lag ein dünner Nebel. Niemand sprach ein Wort.",
    "glad": "Das ist ja wunderbar! Ich freue mich so sehr, dich endlich wiederzusehen.",
}
CLIPS = [("erzaehler", "calm"), ("mira", "calm"), ("mira", "glad")]
LINES = [  # (id, voice, mood, text, pause after it in ms)
    ("1", "erzaehler", "calm", "Am Abend stand Mira am Fenster und sah auf die leere Straße hinunter.", 550),
    ("2", "mira", "calm", "Heute kommt er bestimmt nicht mehr.", 250),
    ("3", "erzaehler", "calm", "Da klopfte es dreimal leise an die Tür.", 1400),
    ("4", "mira", "glad", "Du bist wirklich gekommen! Ich habe so lange auf dich gewartet.", 0),
]


def main(target, small=False):
    global CLIPS, LINES
    seeds = [11, 12, 13, 14]
    if small:
        CLIPS, LINES, seeds = CLIPS[:2], LINES[:2], seeds[:2]
    if psutil.virtual_memory().available < 5 * 2**30:
        raise SystemExit("less than 5 GB main memory free, not starting")
    target = Path(target)
    target.mkdir(parents=True, exist_ok=True)
    key = secrets.token_urlsafe(24)
    door = FakeDoor(key)
    env = dict(os.environ, NOVEL_STUDIO_URL=door.url, NOVEL_STUDIO_KEY=key, PYTHONUTF8="1", PYTHONUNBUFFERED="1")
    flags = getattr(subprocess, "CREATE_NEW_PROCESS_GROUP", 0)
    script = Path(__file__).resolve().parent.parent / "main.py"
    worker = subprocess.Popen([sys.executable, "-B", str(script), "--poll", "1", "--cache", str(target / "cache")],
                              env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding="utf-8",
                              errors="replace", creationflags=flags)
    log, memory = [], [0]

    def read():
        for line in worker.stdout:
            log.append(line.rstrip())
            print(line, end="", flush=True)

    main_memory = {"worker_peak_working_set_mb": 0, "worker_peak_committed_mb": 0, "least_free_mb": 10**9}

    def watch_main_memory():
        try:
            tree = [psutil.Process(worker.pid)]
            tree += tree[0].children(recursive=True)
            infos = [p.memory_info() for p in tree]
            for name, value in (("worker_peak_working_set_mb", sum(i.rss for i in infos)),
                                ("worker_peak_committed_mb", sum(i.vms for i in infos))):
                main_memory[name] = max(main_memory[name], value // 2**20)
            main_memory["least_free_mb"] = min(main_memory["least_free_mb"], psutil.virtual_memory().available // 2**20)
        except psutil.Error:
            pass

    def guard():
        with open(target / "free-memory.txt", "w", encoding="ascii") as out:
            while worker.poll() is None:
                free = psutil.virtual_memory().available / 2**30
                out.write(f"{time.strftime('%H:%M:%S')} {free:.2f}\n")
                out.flush()
                main_memory["least_free_mb"] = min(main_memory["least_free_mb"], int(free * 1024))
                if free < 0.8:
                    print(f"only {free:.2f} GB free: killing the worker", flush=True)
                    for process in psutil.Process(worker.pid).children(recursive=True) + [psutil.Process(worker.pid)]:
                        process.kill()
                    return
                time.sleep(1)

    def watch():
        while worker.poll() is None:
            watch_main_memory()
            try:
                used = subprocess.run(["nvidia-smi", "--query-gpu=memory.used", "--format=csv,noheader,nounits"],
                                      capture_output=True, text=True).stdout.split()
                memory[0] = max(memory[0], int(used[0]))
            except (OSError, IndexError, ValueError):
                pass
            time.sleep(1)

    def before():
        out = subprocess.run(["nvidia-smi", "--query-gpu=memory.used", "--format=csv,noheader,nounits"],
                             capture_output=True, text=True).stdout.split()
        return int(out[0]) if out else 0

    report = {"card_used_before_mb": before(), "seconds": {}}
    threading.Thread(target=read, daemon=True).start()
    threading.Thread(target=watch, daemon=True).start()
    threading.Thread(target=guard, daemon=True).start()

    def wait(*ids):
        started = time.monotonic()
        while not all(i in door.done or i in door.failed for i in ids):
            if worker.poll() is not None or door.failed or time.monotonic() - started > 3600:
                raise SystemExit(f"the run stopped: {door.failed}")
            time.sleep(1)
        return round(time.monotonic() - started, 1)

    def save(task_id, name, file_name):
        (target / file_name).write_bytes(door.files[task_id][name][1])

    try:
        ids = []
        for number, (voice, mood) in enumerate(CLIPS):
            task_id = f"clip{number}"
            door.add_task(task_id, "clip", {"language": "de", "description": VOICES[voice][0], "mood": mood,
                                            "text": REFERENCE[mood], "seeds": seeds})
            ids.append(task_id)
        report["seconds"]["clips"] = wait(*ids)
        chosen = {}
        for task_id, (voice, mood) in zip(ids, CLIPS):
            clips = door.done[task_id]["clips"]
            for clip in clips:
                save(task_id, clip["file"], f"{voice}-{mood}-{clip['seed']}.flac")
            best = min(clips, key=lambda c: (c["cut"], -c["words"], c["seconds"] > 12,
                                             abs(c["pitch"] - VOICES[voice][1])))
            chosen[voice, mood] = (door.add_sound(door.files[task_id][best["file"]][1]), best["seed"])
            report[f"{voice}-{mood}"] = {"chosen": best["seed"], "clips": clips}
        door.add_task("speak", "speak", {"language": "de", "names": ["Mira"], "lines": [
            {"id": i, "text": text, "clip": chosen[v, m][0], "clipText": REFERENCE[m], "seed": 1000}
            for i, v, m, text, _ in LINES]})
        report["seconds"]["speak"] = wait("speak")
        lines = {line["id"]: line for line in door.done["speak"]["lines"]}
        report["lines"] = list(lines.values())
        items = []
        for i, *_, pause in LINES:
            save("speak", lines[i]["file"], f"line-{i}.flac")
            items.append({"id": i, "sound": door.add_sound(door.files["speak"][lines[i]["file"]][1]), "pause": pause})
        door.add_task("mix", "mix", {"title": "Probe", "album": "Novel Studio", "track": 1, "language": "de",
                                     "items": items})
        report["seconds"]["mix"] = wait("mix")
        save("mix", "play", "play.m4b")
        report["play"] = door.done["mix"]
    finally:
        if worker.poll() is None:
            worker.send_signal(getattr(signal, "CTRL_BREAK_EVENT", signal.SIGINT))
            try:
                worker.wait(60)
            except subprocess.TimeoutExpired:
                worker.kill()
        time.sleep(1)
        report["worker_exit"] = worker.returncode
        report["card_peak_used_mb"] = memory[0]
        report["main_memory"] = main_memory
        report["log"] = log
        (target / "report.json").write_text(json.dumps(report, indent=1, ensure_ascii=False), "utf-8")
        door.close()
    print(json.dumps({k: v for k, v in report.items() if k != "log"}, ensure_ascii=False))


if __name__ == "__main__":
    main(sys.argv[1], "--small" in sys.argv[2:])
