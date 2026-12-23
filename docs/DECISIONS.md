# Decisions

- 2026-12-21: The prototype is kept as source in `prototype/`; its asset file, pictures, sound, voice models and library stay on the machine (`.gitignore`). *Why:* they hold the text and figures of a published novel and private chapters, and what is pushed once stays in the history (C-06), even if the repository becomes public later.
- 2026-12-21: The app is called **Novel Studio** (`novel-studio`), before that Lichtspiel. *Why:* the owner's choice; it says what it is and fits audio plays too.
- 2026-12-21: Novel Studio is an app on base, made with `new-app.sh` from base 2.0.1-dev.67; the results are an audio play and a video for Jularr. *Why:* the owner's choice.
- 2026-12-21: Audiobooks and audio plays in Jularr are built in a chat of their own. *Why:* the owner's choice; Jularr is being redesigned at the same time.
- 2026-12-21: The example list of the start app stays until the first own page replaces it. *Why:* it shows the pattern. Gone since 2026-12-22, with its tables and the files page.

- 2026-12-22: The scope is decided point by point in [SCOPE.md](SCOPE.md). *Why:* the owner went through every feature.
- 2026-12-22: Sounds come from a free collection first and from a model only when one is missing; music comes from a model. *Why:* recordings are the same in every episode and cost no computing time; own music gives each story its own sound.
- 2026-12-22: Voices are made with Qwen3-TTS. *Why:* the owner compared five versions of the same scene by ear; it was far better than Chatterbox and Supertonic.
- 2026-12-22: Everything runs by itself from the pasted text to the finished audio play; the editor is only for improving, and everything can also be done by hand. Nothing waits for a release of the universe any more. *Why:* the owner's decision; the AI and the fixed code shall do the whole work.
- 2026-12-22: The app is usable from end to end first, universe, music, pictures and video follow. *Why:* the owner's wish after long sound tests; a whole short way shows more than a perfect part.
- 2026-12-22: The worker asks the app for tasks and runs as a plain Python program on the PC first, a container later. *Why:* no open port on the PC, and the models already run there; the container costs memory the PC lacks now.
- 2026-12-22: A task of the worker is named by its lease, a new id for every time it is given out. *Why:* so only the one who holds it can answer, without the worker having to prove more than the key.
- 2026-12-22: One AI order per person at a time: a second chapter waits for the first. *Why:* base allows one order; going on without the AI would spoil the chapter.
- 2026-12-22: Sound files lie in a folder per story and are swept when the story is gone, not deleted in the delete of a person. *Why:* the rows go with the person by the database; base calls a hook only for a delete with a choice.
- 2026-12-22: The studio's services are no tools of the owner's AI yet. *Why:* nobody asked for it, and pages come first (CODE-08).
- 2026-12-22: A chapter or story without a title gets the first line of the text if it looks like a heading, else "Kapitel n". *Why:* nothing shall stop the one button.
- 2026-12-22: A sentence is changed on a page of its own, not in the list. *Why:* on a phone a dialog with player and fields is easier than controls in every row.
- 2026-12-22: Large AI jobs are switched on on the page "Speaking program" (1000 calls per order). *Why:* a chapter is one order, and base has no field for the setting.
- 2026-12-22: The new chapter page asks for the text first; story and title are folded below. *Why:* the text is the only thing needed.
- 2026-12-23: A chapter in another language than its story's is translated first, line by line, and everything after works on the translation; without the AI it fails. *Why:* a foreign text read with the voices of the story is useless, and kept lines let a run go on without asking twice.
- 2026-12-23: The prototype is not part of the repository any more. *Why:* its help text and defaults name figures of a published novel, and the app shares no code with it.
- 2026-12-23: The app goes into the store (`store/install.json`) and uses the shared database there; GitHub builds the image from a version tag (`release.yml`). *Why:* an install from the store connects sign-in and AI by itself.
- 2026-12-23: The repository is public and starts with a history of its own. *Why:* the store reads public repositories, and the older history holds the prototype with names from a published novel.

- **The program on the PC connects through base's connect protocol, not with a key a person copies** (2026-12-23). The owner wants to download, open, click Connect, done. The protocol exists and is checked (one-time code, PKCE, loopback return); the old key page goes, nobody uses it. See [PROGRAM.md](PROGRAM.md).
- **The program is carried by the app's own image, not fetched from GitHub** (2026-12-23). So the name of the file can say which app it belongs to, and app, program and worker are always the same version.
- **The window of the program is Avalonia, for Windows only** (the owner, 2026-12-23). Chosen over Windows Forms and a web page in a window: made for desktop programs, and it can carry other desktop programs of the family later. It starts with Windows and works in the background, games and full screen go first, and it asks which drive the 15 GB go to (all three his choice).
- **The program is trimmed, and Avalonia's build telemetry is left out** (2026-12-23). Trimmed (partial) the file is 22 MB instead of 49; the package `Avalonia.BuildServices` comes with Avalonia and would send data about every build, so its assets are excluded.
- **The window of the program has the look of base and shows what goes on** (the owner, 2026-12-23, after the first real install). The small neutral window hid the steps, the speed and the time left, seemed to jump back from installing to loading, and did not look like the family.
- **A folder is chosen, not a drive** (the owner, 2026-12-23). In a folder that already holds something the program makes one of its own, because it sets rights on it and deletes it when it is uninstalled.
- **The browser goes back to the app after Allow** (the owner, 2026-12-23). A page the program did not open by script cannot close itself, so the bare "you can close this window" was a dead end.
- **Up to 4 connections, and the voices load while the libraries are installed** (2026-12-23). Measured on the owner's PC: one connection to the hub 3 to 53 MB/s, four 66 to 70, eight hardly more.
- **pip installs with `--no-compile`** (2026-12-23). Compiling all 13,800 Python files of the libraries costs about a minute of processor time (measured) and writes as many files; Python compiles only what it imports, when it does.
- **The window uses Segoe UI Variable, not Inter Tight** (2026-12-23). The licence would allow a converted file, but base ships only the variable web font, and Avalonia would need one still font per weight; the approved draft was shown without Inter Tight.
- **The page of the speaking program is built from base's own parts** (number tiles, meter, rows), with no styles of its own (2026-12-23). The steps have icons where the draft had numbers. It names only the chapters of the person who looks: stories belong to their person, even for the administrator.
- **A chapter with new figures waits for the person** (the owner, 2026-12-23, after the approved draft). A wrong or doubled figure costs a voice and every sentence it says, so the check comes before the speakers. A switch per person turns it off (base's own setting of a person); no chapter from before the update waits.
- **Changing a figure is a dialog of its own, not a row that opens** (2026-12-23). Base has the dialog, it works without script, nothing on the page jumps and a live update does not touch it.
