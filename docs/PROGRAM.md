# The program on the PC

The speaking program for Windows: one file to download, one click to connect. It takes the place of setting up Python and a
key by hand. This page is the contract between the app (`src/`) and the program (`program/`); what the worker does is in
[WORKER.md](WORKER.md) and [PIPELINE.md](PIPELINE.md).

## What a person does

1. In the app, *Settings → Speaking program* (also a step of the setup): **Download**.
2. Open the file. A small window says what will happen; **Connect** opens the browser, where the person is signed in.
3. **Allow** in the browser. The program fetches the rest by itself (about 15 GB) and starts to work.

No key, no command, no address to type.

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
  (`code`, `code_verifier`, `return`), never follows a redirect, and answers the browser with a short page. The listener lives
  only while the program waits, 10 minutes at most.
- The key is kept encrypted for the Windows user (DPAPI), is given to the worker in its environment, and is never written to
  a log or a command line. *Disconnect* calls `DELETE /api/connect/me` and forgets it. 401 at the door: the window asks to
  connect again.

## The door, besides the tasks (`/api/worker/v1`, bearer key)

| | |
|---|---|
| `POST /state` | `{name, version, phase, step?, done?, total?, code?}` → 204. `phase`: `setup`, `ready`, `working`, `waiting`, `problem`. `step` (with `setup`): `python`, `libraries`, `models`; `done` and `total` in bytes. `code` (with `problem`): `no_card`, `disk_full`, `download_failed`, `install_failed`, `worker_stopped`. At a change, during the setup at most every 5 seconds, else once a minute. |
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
  `cache`, about 15 GB) goes to a drive the person chooses after connecting; the fixed drive with the most free space is suggested.
  On the system drive it lies beside the small data, on another in `<drive>:\NovelStudioSpeaker`, which only this Windows user
  (and the system and administrators) may change.
- Setup, each step can be stopped and goes on where it was: check (NVIDIA card with 8 GB or more, 25 GB free) → Python 3.12
  (the embeddable package of python.org, SHA-256 fixed in the program) → libraries (`worker/requirements.lock`, every file with
  its hash, `--require-hashes`) → models (`worker/fetch.py`, revisions fixed).
- Then it runs `python main.py --events` as a child in a job object, so the child never outlives it. The worker writes one JSON
  line per change: `{"state":"ready|working|waiting|offline|refused","kind":"clip|speak|mix"}`. A worker that ends by itself is
  started again after 5, 30, 120 seconds; after three times in ten minutes it is a `problem`.
- Games go first: while a game or anything else fills the whole screen, it pauses, lets go of the graphics card within 30 seconds, and
  goes on by itself one minute after. The app sees `waiting`.
- It lives beside the clock: open, pause, start with Windows (on after the setup, can be switched off), end. Closing the window
  keeps it running. One instance only.
- Update: at the start and every 6 hours it asks `GET /program`. Another version: fetched, size and SHA-256 checked, put in place
  while nothing is being spoken, started again. It only ever comes from the app it is connected to.
- German and English, after Windows; light and dark, after Windows.

The file is not signed yet: Windows warns when it is opened for the first time (*More info → Run anyway*).
