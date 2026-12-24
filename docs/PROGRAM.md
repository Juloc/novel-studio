# The program on the PC

The speaking program for Windows: one file to download, one click to connect. It takes the place of setting up Python and a
key by hand. This page is the contract between the app (`src/`) and the program (`program/`); what the worker does is in
[WORKER.md](WORKER.md) and [PIPELINE.md](PIPELINE.md).

## What a person does

1. In the app, *Settings → Speaking program* (also a step of the setup): **Download**.
2. Open the file. A small window says what will happen; **Connect** opens the browser, where the person is signed in.
3. **Allow** in the browser, which then goes on to *Settings → Speaking program* by itself and shows the same progress as the window.
4. Choose a folder in the window. The program fetches the rest by itself (about 15 GB) and starts to work.

No key, no command, no address to type.

*Settings → Speaking program* shows each connected PC as it is now, without reloading: in the setup the percent, speed, time left and the three steps with their amounts; ready, the way to put in a chapter; while it speaks,
the chapter and how many sentences are spoken (another person's chapter is not named); a problem in words. *Disconnect PC* is base's revoke. Then the download is a quiet line below.
The program's 303 reaches this page from `http://127.0.0.1`, another site to the browser, which holds back the strict session cookie: the page is bounced once by base (`BounceCrossSite`), so a signed-in person sees it and no sign-in form.

## Connect

Base's connect protocol (CONTRACT-03), nothing of our own. The app is the granter, the program is the asking app.

- The app offers one right, `speak`, in `BaseAppOptions.Connect`. The worker door accepts the key of a connected app with it.
- The address of the app is in the name of the file: `Novel-Studio-Speaker_<host>.exe`, a port after `+`
  (`_localhost+8080`). What the browser adds (` (1)`) is ignored. No address in the name, or a wrong one: the window asks for it.
  Always https; http only for `localhost`, `127.0.0.1` and `::1`.
- The program listens on `127.0.0.1` only, on a port it chose once at random from 47800 to 48799 and keeps (so two PCs are two
  connected apps; base keeps one key per origin). It opens
  `/settings/worker/connect?app=Novel Studio (<PC>)&return=http://127.0.0.1:<port>/back&want=speak&state=…&code_challenge=…&code_challenge_method=S256`.
- `/settings/worker/connect` is the app's own page: "Allow this PC to speak for Novel Studio?" with the name of the PC and one button.
  Base's consent page `/connect` shows an address and a return path, which says nothing to a person when the asking app is a program
  on their own PC. Only the page is ours (a stopgap until base has one for programs, C-14): the checks (`ConnectRules`), the grant
  (`GrantConnect`), its confirmation and the exchange are base's. It takes only `return=http://127.0.0.1:47800…48799/back` and only the
  right `speak`; anything else is refused.
- `/back` checks `state` and `iss`, the program exchanges the code at `POST /api/connect/token`
  (`code`, `code_verifier`, `return`), never follows a redirect, and sends the browser on with 303 to `<app>/settings/worker`, after *Allow* and after *Deny* alike: no dead
  end is left open. Only when the exchange fails, or for a request that is not ours, it answers with a page of its own, in the look of
  the window. The listener lives
  only while the program waits, 10 minutes at most.
- The key is kept encrypted for the Windows user (DPAPI), is given to the worker in its environment, and is never written to
  a log or a command line. *Disconnect* calls `DELETE /api/connect/me` and forgets it. 401 at the door: the window asks to
  connect again.

## The door, besides the tasks (`/api/worker/v1`, bearer key)

| | |
|---|---|
| `POST /state` | `{name, version, phase, step?, done?, total?, code?}` → 204. `phase`: `setup`, `ready`, `working`, `waiting`, `paused` (by the person; in the middle of the setup with its numbers), `problem`. `step` (with `setup`): `python`, `libraries`, `models`; `done` and `total` in bytes. `code` (with `problem`): `no_card`, `disk_full`, `download_failed`, `install_failed`, `worker_stopped`. At a change, during the setup at most every 5 seconds, else once a minute. With `setup` also `parts`: `{libraries, install, models}`, each `{done, total}` (bytes; for `install` the number of libraries), `percent` (0 to 100, the whole setup), `speed` (bytes per second, absent when nothing is loaded) and `left` (seconds, absent while it is not known). A paused setup stays `setup` and is told without `speed` and `left`. `step`, `done` and `total` stay for an app or a program of an older version. The app refuses the whole report when `parts` lacks a part or names another one, when done is more than total, or when a number is negative or beyond nonsense limits (10 TB, 100 GB/s, 31 days); it keeps these numbers only during `setup`. |
| `GET /now` | what is spoken: `{current, next}`. `current` (or null) is `{novel, chapter, done, total, id, own, step, voices: {done, total}, figure, text, number, left}`: `done` and `total` count sentences; `step` is `translating`, `voices`, `speaking` or `mixing` (the kind of the task this program holds); while it is `translating`, `done` and `total` count lines, not sentences; `translation` (only there when true) says that the PC translates or translated this chapter, so the steps start with it; `voices` the figures of the chapter and how many have their voice; `figure` (null: the narrator), `text` (at most 300 characters) and `number` the first sentence of a speak task; `left` seconds from the pace at which the chapter's last sounds were made (a break of more than 10 minutes starts anew), null while unknown. `next` (at most 8, in the order they are given out) is `{novel, chapter, total, id, own, done}`, with `step: "translating"` for one that waits for its translation (its numbers count lines). Names, texts and ids only of chapters of the person who connected the program (`own`); those of other people have empty names, no id, figure, text or number. The fields after `total` are new: an older program reads the rest as before. The program asks every 10 seconds while its window is open, every 30 seconds while it works with the window closed (the tray needs it), and never writes a title or text to a log. The worker asks it too while main memory is short: with nothing to do it is `ready`, not `waiting`. `current` is the chapter of a task this program holds (the app remembers which program took it), `next` are chapters whose tasks wait for any program. |
| `POST /first` `{chapter}` | "speak this now" → 204: the chapter goes to the front of the order (PIPELINE "The worker"), the one that was being spoken right after it; the running task ends normally and nothing is made again. 404 for a chapter that is not the person's who connected the program; a finished one stays as it is. |
| `GET /program` | `{version, sha256, size}` of the program this app carries; 404 `no_program` when the build has none |
| `GET /program/file` | the program itself |

For the browser: `GET /settings/worker/program` (session, right of the speaking program) sends the same file under its name
with the address. The app reads it from `program/NovelStudioSpeaker.exe` beside its own files; the image carries it.

## The program

- `program/`: .NET 10 with Avalonia (the owner's choice), self-contained, one file for win-x64; no other packages. The logic is in
  a library without a window. It is built in the Dockerfile on Linux and carries `worker/` inside, so app, program and worker are always one version.
- It installs itself for the user, without administrator rights: `%LOCALAPPDATA%\Programs\NovelStudioSpeaker`, a start menu entry,
  an entry under *Installed apps* that removes everything it made. Small data in
  `%LOCALAPPDATA%\NovelStudioSpeaker`: `logs` (small, rotating), `settings.json`, `key.bin`. The large part (`python`, `models`,
  `cache`, about 15 GB) goes to a folder the person chooses after connecting, with Windows' own folder dialog; suggested is
  `<drive>:\Novel Studio Stimmen` on the fixed drive with the most free space. A chosen folder that is empty or already ours is used
  itself; in any other one the program makes `Novel Studio Stimmen` inside, so it never changes the rights of, or deletes, a folder with
  other people's files. Only this Windows user (and the system and administrators) may change the folder. Refused with a reason: too
  little room, not a fixed local drive, a folder of Windows or of installed programs, a path too long for the libraries (more
  than 100 characters). The person's own places (profile, desktop, documents, downloads, pictures, music, videos) and the top of a
  drive are never used themselves, even when empty. A folder is ours when it holds `novel-studio-speaker.folder` (the file also says
  whether the program made it; only then it is deleted when empty), or when an older version chose it. Uninstall removes `python`,
  `models` and `cache` in it, nothing else.
- *Move* puts the large part into another folder: the worker ends, everything is moved (between drives: copied, checked, then the old
  one deleted) and the worker starts again. Broken off, the old folder is still whole and stays in use: what is planned is
  written into `settings.json` first, and the next start puts the old folder back together. A folder that is held for a
  moment is tried again; an old folder that cannot be removed yet does not count as a failed move, it goes at a later start.
- Setup, each step can be stopped and goes on where it was: check (NVIDIA card with 8 GB or more, 25 GB free) → Python 3.12
  (the embeddable package of python.org, SHA-256 fixed in the program) → libraries (`worker/requirements.lock`, every file with
  its hash, `--require-hashes`) → models (`worker/fetch.py`, revisions fixed). The models are loaded while the libraries are being
  installed. Large files come over up to 4 connections at once (one alone was measured between 3 and 53 MB/s, four at about 70), each
  part is kept across a break (`<file>.part`, and `<file>.part.map` for a file loaded in ranges), and the SHA-256 of the whole file
  is checked at the end. pip runs with `--no-compile`. In the percent the install counts like 1.5 GB of loading.
- The window has the look of base (raised buttons, plates, set-in fields, the accent of the app) in five states of the approved draft:
  connect, folder, setup, speaking, and problems in the same frame. The setup shows its three steps from the start (load the program
  parts, install them, load the voices) with their amounts, the whole in percent, the speed and the time left. Speaking shows the
  chapter, the time left, the steps *Stimmen*, *Sätze* and *Zusammensetzen* with their counts (before them *Übersetzen* for a chapter this PC translates or translated; while it does, the window says *Übersetzt gerade* and counts lines), the sentence being spoken with who
  speaks it, and under *Danach* what comes next, each own chapter with *Jetzt sprechen* (`POST /first`); then the switches *pause for
  games* and *start with Windows*, and the folder. While a voice model is loaded, or main memory is short (how much is free and
  needed), a line says so. Another person's chapter is *Ein anderes Kapitel*, without title or text, and cannot be moved.
- Then it runs `python main.py --events` as a child in a job object, so the child never outlives it. The worker writes one JSON
  line per change: `{"state":"ready|working|waiting|offline|refused","kind":"clip|speak|mix"}`, with `"loading":true` while a voice model
  is loaded and `"free"` and `"need"` (GB of main memory) while it waits for memory; a program that does not know them ignores them. A worker that ends by itself is
  started again after 5, 30, 120 seconds; after three times in ten minutes it is a `problem`.
- Games go first (a switch, on at the start): while a game or anything else fills the whole screen, it pauses, lets go of the graphics card within 30 seconds, and
  goes on by itself one minute after. The app sees `waiting`.
- It lives beside the clock. The icon is the mark of the app in a ring, drawn in code at the size of the taskbar's scaling: idle an
  empty ring, working filled by the percent, paused (by the person or for a full screen) with two bars; it is drawn again only when
  that changes. The tooltip says chapter, sentence and percent. The menu: a head line (not clickable) with the time left as well,
  *Öffnen*, *Pause* / *Weiter*, *Als Nächstes sprechen* with the waiting own chapters, *Mit Windows starten* (on after the setup, can
  be switched off), *Verbindung trennen*, *Beenden*. A left click opens the window. Closing the window keeps it running. One instance only.
- The task manager shows it as *Novel Studio Sprechprogramm* (the file description of the exe).
- Update: at the start and every 6 hours it asks `GET /program`. Another version: fetched, size and SHA-256 checked, put in place
  while nothing is being spoken, started again. It only ever comes from the app it is connected to.
- German and English, after Windows; light and dark, after Windows.

The file is not signed yet: Windows warns when it is opened for the first time (*More info → Run anyway*).
