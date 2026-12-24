# Changelog

Versions follow SemVer. The version stands in `Directory.Build.props`.

## 0.1.0-dev.11 (2026-12-24)

- On a phone, "Ändern" beside a figure is a round key with a pen, next to the name.
- The app stands on a newer version of its base. The long text of a chapter now goes on by itself when you scroll to its end, and a few parts look a little different.

## 0.1.0-dev.10 (2026-12-24)

- A figure that is angry, afraid, glad, sad or whispers now sounds like the same person as when it is calm. Voices for a mood are tried several times and compared with the calm one; if none is close enough, the calm voice speaks the sentence.
- Making the voices of a chapter can take a little longer because of this.

## 0.1.0-dev.9 (2026-12-24)

- A translated chapter shows its text on its page as soon as the translation is done, so you can read it before the PC starts speaking.
- The page of a running chapter no longer loads itself again every few seconds.

## 0.1.0-dev.8 (2026-12-24)

- A chapter in another language is now translated for free by the speaking program on your PC (Ollama with TranslateGemma). If you do not like it, "Mit Claude übersetzen" translates it again with Claude.
- The speaking program shows the translation: "Übersetzt gerade" with the lines done.
- A new setting "Übersetzen mit" (Einstellungen, Übersetzen): "Mein PC, kostenlos" or "Claude, besser".
- The heading of the figures no longer touches the notice above it.

## 0.1.0-dev.7 (2026-12-23)

- A chapter shows the figures that were found in it, with how often each is named. You can change them, put two together, take one out or add one that is missing.
- A chapter with new figures waits for "Fine, go on" before the speakers are looked for. A switch turns the waiting off; the bell tells you when a chapter waits.
- Chapters made before show their figures too.
- The role of a figure is written in the story's language.
- The icon beside the clock shows that the PC is working: a ring fills with the progress, and two bars show a pause. Its menu names the chapter, the sentence and the time left.
- A waiting chapter can be spoken first, from the icon's menu or the window ("Jetzt sprechen"). The interrupted one goes on right after it, and nothing is made again.
- The window shows the steps of the chapter (voices, sentences, putting together), the sentence being spoken, and says in plain words when a voice model is loading or memory is short.
- The speaking program no longer learns the titles of other people's chapters.
- The task manager lists it as "Novel Studio Sprechprogramm".

## 0.1.0-dev.6 (2026-12-23)

- A chapter in another language than the story's, for example a Japanese one for a German story, is translated by the AI first; then it becomes the audio play as usual. The original is kept.
- A chapter made earlier from such a text can be translated from its page.

## 0.1.0-dev.5 (2026-12-23)

- The list of chapters and the page of a chapter show the same progress.
- The bar no longer fills from the start each time something changes, and every action of a chapter stands in the bar at the bottom instead of behind the three dots (base 2.0.1-dev.80).

## 0.1.0-dev.4 (2026-12-23)

- The window of the speaking program has the look of the app and shows the three steps of the setup from the start, with percent, speed and time left; while it speaks, the chapter, the sentence and what comes next.
- Any folder can be chosen for the voices, and they can be moved to another one later.
- Setting up is faster: up to four connections at once, and the voices load while the program parts are being installed.
- After *Allow* the browser goes back to the page "Speaking program", which shows the same progress as the window, live.
- With nothing to do the program says "ready", also while main memory is short.

## 0.1.0-dev.3 (2026-12-23)

- The speaking program for Windows (`program/`, built into the image): one file, one click to connect, then it sets up Python, the libraries and the voices by itself on the drive the person chooses, lives beside the clock and updates itself from the app. While a game or film fills the screen it pauses and lets go of the graphics card. No admin rights; it can be removed under *Installed apps*.
- The program on the PC connects with one click through base's connect protocol (right `speak`). The key a person copied is gone, with its table; an old key no longer works.
- The app tells the connected programs which version of the speaking program it carries and sends it; an administrator downloads it at `/settings/worker/program`, the name of the file carries the address of the app.
- The page "Speaking program" offers the download with three steps, and shows each connected program with what it does now and a way to take its access back.
- The guided setup asks to download and connect the program.
- Connecting asks one plain question, "May this PC speak?", instead of showing addresses; the page of the speaking program refreshes itself while a program reports.

## 0.1.0-dev.2 (2026-12-23)

- Can be installed from the store: `store/install.json`, and GitHub builds the image from a version tag.
- The prototype is not in the repository any more.

## 0.1.0-dev.1 (2026-12-22)

- A chapter text becomes an audio play by itself: split, figures, speakers and moods, voices, speaking and mixing in background jobs; the worker on the PC takes its tasks through `/api/worker/v1`.
- Pages: chapters, new chapter (text or text file), one chapter with its progress, player, text and download, improving sentence by sentence, figures and voices, the speaking program's key, guided setup, a bell message when a play is ready or failed.
- The example list of the start app is gone, with its pages, tables and files.
- Built on base 2.0.1-dev.70.
