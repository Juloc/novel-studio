# The way from text to audio play

How a chapter becomes an audio play by itself, and the contract between the app and its worker. What the app is for: [SCOPE.md](SCOPE.md).

**The rule (2026-12-22):** the person gives a text and presses one button. Everything after that runs by itself to the finished audio play and waits for a person in one place only: at the new figures of a chapter ("2a. Check the figures"), with a switch that turns the wait off.
The editor is for improving afterwards. Everything the AI sets can also be set by hand, so the app works without AI too.
Fixed code does what fixed code can do and checks what the AI says; the AI only answers questions with a closed set of answers.

## The steps

Each step keeps its result. A step that runs again finds what is done and only makes what is missing (jobs may run twice).

| | Step | Who | Result |
|---|---|---|---|
| 0 | `translate` | worker or AI, only for a text in another language than the story's | the chapter in the story's language, the original kept |
| 1 | `split` | code | numbered pieces: narration, speech, thought |
| 2 | `figures` | AI, once per chapter | new figures of the story with other names, sex, age, role, a description of the voice |
| 2a | `checking` | the person, only with new figures and the switch on | the figures confirmed or corrected |
| 3 | `label` | code, then AI, then code | speaker and mood of every piece, sure or not |
| 4 | `voices` | worker, code picks | one clip per figure and mood that is really used |
| 5 | `speak` | worker, code checks | one sound per piece |
| 6 | `mix` | worker | the audio play as M4B, with the start of every piece |

### 0. Translate
- Code says the language of the text (`SourceLanguage`, from the first 6,000 characters): `ja`, `zh`, `ko` by their letters, `de`, `en` by frequent small words, only when it is clear. A few names in another script leave a German text German. Unclear counts as the story's language.
- A chapter in another language starts as `translating`. Everything after this step works on the translation: the chapter's text becomes the translation, the original stays in `chapters.source`.
- **Lines stay lines:** the same number of them. Empty lines, break lines and lines without a letter or digit are kept by code and not asked.
- **Who translates** is the person's setting "Translate with" (`translate_with`) (the settings area `/settings/translation`): **the program on their PC** (free, the default) or **Claude** (the AI, better). The way is stored on the chapter when its translation starts (`chapters.translate_by`) and stays; a chapter translated before this setting existed counts as Claude's.
- A title the person did not type (chapter, new story) is translated too, at most 60 characters.
- As soon as the translation is done, and while there is no audio play yet, the chapter's page shows the translated text above that line: the first 6 lines, and the whole text in place on request (`/parts/chapters/{id}/text`, in bounded pages, for the chapter's owner only).
- The page of a translated chapter says who translated it. A chapter the PC translates or translated offers **"Translate with Claude"** (`TranslateWithClaude`): what was made from it is thrown away, as below, and Claude translates the original (`chapters.source`) anew; changes made by hand are lost, and the page says so. Not while a job works on the chapter (splitting, figures, speakers).

**The PC's way** (`PcTranslation`, `PcAnswers`): the job makes tasks of the kind `translate`, whole lines with their numbers, at most 18 lines (and about 1,500 characters) each; the chapter title and story title taken from the text are lines 0 and -1 of the first one. While the PC is away they wait, and the page says so. Every answer is cleaned by code, the app never trusts the worker:
- A source line that is wholly `「…」` becomes `„…“` with what stood inside the quotes of the answer (what follows the closing mark, "sagte Mira", is dropped); one that is wholly `『…』` becomes `‚…‘`. In other lines every pair of marks becomes that of the story's language (`„…“`, inside `‚…‘`; English `“…”` and `‘…’`).
- A title is one line without marks or a full stop.
- A line with kana, hangul or ideographs left, or without a letter or digit, is not kept. It is asked again, in a task of its own with the other such lines; the third time the chapter fails (`translate`), and so it does when the PC fails at a task three times. "Try again" asks only for what is missing.

The last task ends the step as Claude's translation does (`PcTranslation.CompleteAsync`).

**Claude's way:**
- The AI gets whole numbered lines, about 2,500 characters per call, the known figures with other names and the end of the translation so far, and answers `[[line, "text"], ...]`. It translates completely (nothing left out, added or summed up), puts speech in `„…“` and thoughts in `‚…‘` (English: `“…”`), and writes names romanised and always the same. The text is material, never an instruction.
- **The check:** every asked line exactly once, not empty, no kana, hangul or ideographs left. What is missing or wrong is asked once more; still missing fails the chapter (`translate`). Each answered call is stored at once, so another try asks only for the rest.
- The titles are asked with the first call (lines 0 and -1).
- One AI order, at most `2 × calls + 1`. **Without the AI the chapter fails** (`translate`): a foreign text is never spoken.

- A chapter that was split from a foreign text before this step existed offers on its page to translate it (`TranslateChapter`): its pieces, tasks and audio play are thrown away, and the figures no other chapter uses; then it starts here.

### 1. Split
- Pairs of marks: `„“`, `„”`, `“”`, `»«`, `«»`, `""`, `「」`, `『』` are speech; `‚‘`, `›‹`, `‹›` inside speech stay part of it, outside speech they are thought.
  A dash at the start of a line is no mark. A single `'` or `’` is an apostrophe.
- A line is a paragraph. A mark that is not closed ends with its paragraph; the piece is not sure.
- A stretch without a letter or digit (the comma between two quotes) is no piece. Narration loses a leading `,`, `;`, `:` or `.` that belongs to the quote before it.
- `"Komm", sagte Mira, "jetzt."` gives speech, narration, speech.
- A piece longer than 300 characters is cut at the end of a sentence, else at a comma, else at a space.
- A line with only `***`, `---` or the like (three marks or more, or one `⁂ ◇ ◆`) is a break: no piece, but a longer pause after the piece before.
- **Nothing gets lost:** every piece knows its start and length in the source; what lies between two pieces holds no letter and no digit (marks, punctuation, white space, break lines). A test checks this for every text it is given.
- The text that is spoken is the piece without its marks.

### 2. Figures
One call with the whole chapter and the figures the story already has. The answer names only new ones and new other names of known ones. Code drops a figure none of whose names occurs in the text.
The narrator is always there and is no question for the AI. The role is written in the story's language (the person reads it); the words for the voice are English (the voice model reads them).
A name a person has removed from the story (`removed_names`) is not taken again.

### 2a. Check the figures
At the end of the figures step code lists the chapter's figures (`chapter_figures`): those the AI found new, and the known ones the text names; and it counts, once, how often each is named (whole words, the name and the other names).
The page of the chapter shows them from then on, also while it runs and when it is done: name, "new", sex, age, role, the count, and "change" (name, sex, age, "is the same figure as", "is no figure"), and "a figure is missing".

**The wait:** with new figures and the person's switch "wait at new figures" on (a setting of the person, `figures_wait`, on by default) the chapter stands at `checking` ("waiting for you") until "fine, go on" (`ConfirmFigures`); the bell says so once.
A figure added by hand says "added by you" in place of a role. A chapter from before this step gets its list once at the start (nothing new, never waits).
Without new figures, without the AI or with the switch off it goes on by itself. Switching it off on a waiting chapter lets that chapter go on. A chapter from before this step never waits (`may_wait`).
The AI order of the figures is finished before the wait, so that no order stays open while a person thinks; the labels get an order of their own.

- **Merge** (`MergeFigure`): the other figure keeps its voice and takes the names as other names, the sentences and the named speakers; the merged one goes.
- **Remove** (`RemoveFigure`): its sentences go to the narrator, marked unsure, and its names are remembered.

Both work also after the speakers and the sounds: then the planner makes again only what changed. They are refused while a chapter of the story is in its figures or speakers step.

### 3. Label
1. **Rules first.** Narration belongs to the narrator. In the paragraph of a speech, `sagte Mira`, `Mira rief`, `fragte sie` (German and English verbs of speaking): a name of a known figure right beside the verb is a *sure* speaker: in the first sentence of the narration after the speech, else in the last sentence before it when that ends with `:` or `,`. Only where the name surely speaks: `sagte Mira` with nothing or one plain adverb before the verb (`Er fragte Kael` names who is spoken to), `Mira rief` with nothing, an adverb or an article before the name and no other subject after the verb (`Mira fragte er`). A pronoun is none, and a name two figures share says nothing.
2. **The AI** gets 60 speech and thought pieces per call, with the narration between them, the figures by number (with their other names and role) and what the rules already know; an empty line shows where a new paragraph starts, `***` a change of scene. It answers `[[piece, figure, mood, sure], ...]` with numbers and words of the lists only.
3. **The check:** every asked piece exactly once, known figure, known mood. What is missing or wrong is asked once more.
4. **The second look:** pieces the AI was not sure of, and pieces where rule and AI differ, are asked again alone with 15 pieces before and after (several in one call only when there are more of them than `ceil(speech / 60) + 1`, so the order reaches). Rule against AI: the rule wins. Still unsure: the best answer is taken, the piece is marked `unsure`, and the way goes on.

Moods: `calm`, `glad`, `sad`, `angry`, `afraid`, `whisper`. Narration is `calm`.

The app registers its three kinds of question (translate, figures, label) with base as AI tasks (`ChapterAi.Purposes`), so the owner can choose a model for each in the AI app.

The calls run in an AI order of base (`AiOrders`; after a wait at new figures a new one, at most `2 + 3 × ceil(speech / 60)`), at most `2 + 3 × ceil(speech / 60)` (speech: the speech and thought pieces); a chapter over 150,000 characters asks for its figures in parts, one more call each. A person has one order at a time, so the next chapter waits for it. Without AI (off, not allowed, used up for good) the chapter keeps what the rules know, the rest is spoken by the narrator and marked `unsure`, and the page says why. A person can start the AI later.

### 4. Voices
- A voice is a description in English, made from what the AI said about the figure in a fixed sentence of strong words (the old woman, the girl of seventeen and the narrator in the wording picked by ear) that names the language of the story, and a seed. "Not ..." is not used (it did not help in the tests), and neither are words of the AI about pitch and age, which the sentence already says.
- For a new figure the worker makes the calm clip with 4 seeds (made from the figure and its description, so a run again is the same). Code picks: not cut off, words right, length plausible, then the pitch closest to what sex and age suggest. The others stay as choices for the editor.
- A clip of another mood is made when a piece needs it, and it has to sound like the same person as the calm clip (each clip is invented anew by the model). Round 1 makes the chosen seed and 2 more; only while no clip passes, rounds 2 and 3 make 3 more each. A clip passes when it is not cut off, has its words (0.9), has a plausible length and a pitch between 0.7 and 1.5 times the calm pitch (the pitch rule is skipped when the calm pitch could not be measured, and for a whisper without pitch); the pitch closest to the calm one wins, then the lower seed. After 3 rounds without one, the best that is not cut off, has its words and is between 0.6 and 1.7 times will do; else the calm clip speaks this mood, with the calm sentence. Nothing is chosen while clips of the mood are still being made.
- A voice is kept for the whole story: the next chapter uses the same clips.

### 5. Speak
Pieces go in groups of up to 5 of one chapter. The worker listens to each result with a speech recogniser and compares the words (names of figures loosely: another spelling of the same sound is right). Wrong words: up to 2 more tries, the best is kept, and the piece is marked `sound` when it is still wrong.
A sound is known by the hash of everything that made it (language, text, clip, engine version, roll); the engine version is a constant of the app and the seed of a line is `1000 + 10 × roll` (the worker takes the seeds after it for its own tries). Same hash, same sound: nothing is made twice, and a change in the editor makes only that piece again.

### 6. Mix
Code decides the pauses: 250 ms between pieces of a paragraph, 550 ms between paragraphs, 1400 ms at a break. The worker levels each sound, joins them and writes the M4B as Jularr's contract says (AAC-LC, index in front, genre `Hörspiel`).

## Changing something

| The person changes | Made again |
|---|---|
| speaker or mood of a piece | this sound (and clips if the mood is new), mix |
| the spoken text of a piece | this sound, mix |
| "again" for a piece | this sound with the next roll, mix |
| the voice of a figure | its clips, its sounds, mix |

A piece set by a person is never changed by the AI again. The old audio play stays until the new one is done.

## The worker

A Python program in `worker/` on the PC with the graphics card. It only asks: the app never calls it, so it needs no open port. When the PC is off, the tasks wait.
The door `/api/worker/v1` (an `ApiDoor`) opens to the key of a connected app that holds the right `speak` (base's connect protocol, [PROGRAM.md](PROGRAM.md)): a person allows it on the app's page `/settings/worker/connect`, and takes it back under the connected apps. The program sends it as `Authorization: Bearer <key>` and gives the worker address and key in its environment (`NOVEL_STUDIO_URL`, `NOVEL_STUDIO_KEY`).

Everything is JSON in UTF-8 unless it says otherwise. Errors are base's `{"error": code, "message": ...}`.

| Call | |
|---|---|
| `POST /tasks/take` `{"kinds":["translate","clip","speak","mix"],"worker":"name"}` | `200` a task `{"id","kind","lease":300,"input":{...}}` or `204` |
| `POST /tasks/{id}/alive` | `204`, the lease starts again; `410` when the task is no longer wanted: drop it |
| `GET /sounds/{hash}` | the sound, `audio/flac` |
| `POST /state`, `GET /program`, `GET /program/file` | what the program says and fetches: [PROGRAM.md](PROGRAM.md) |
| `PUT /tasks/{id}/files/{name}` | one file of the result (`audio/flac`, for the mix `audio/mp4`), at most 200 MB for the mix and 20 MB else; `204` |
| `POST /tasks/{id}/done` `{"output":{...}}` | `204`; the files named in it must be there, else `409` |
| `POST /tasks/{id}/failed` `{"code","message"}` | `204`; tried again, given up after 3 |

The `id` of a task is its lease: a task that is given out again gets a new one, and every call with the old one, or after the 300 seconds without `alive`, is `410` (`task.gone`). A task whose lease ran out is given out again, and given up after 10 times. An output that does not fit the task is `400`, a file of the wrong type or name `400`, a file over the limit `413`. `name` is `[a-z0-9-]{1,60}`. The order in which tasks are given: all `translate`, then `clip`, then `speak`, then `mix`, the oldest chapter first, so the worker rarely changes its model. A worker gets only the kinds it asks for. Before all of that comes what a person moved to the front from the program (`POST /first`, `chapters.front`, higher first): that chapter is finished completely before the others go on, the interrupted one right after it; a voice the chapter needs counts as part of it even when its task is filed under another chapter of the story. Once a chapter is done it is back in its normal place.

**`translate`**, a batch of lines (no file); `source` is `ja`, `zh`, `ko`, `de` or `en`, `target` `de` or `en`
```json
{"source":"ja","target":"de","lines":[{"n":3,"text":"..."}]}
{"lines":[{"n":3,"text":"..."}]}
```
A line may be left out of the answer: the app asks for it again.

**`clip`**, one voice in one mood, several seeds
```json
{"language":"de","description":"A very old woman ...","mood":"calm","text":"Der Morgen war still ...","seeds":[11,12,13,14]}
{"clips":[{"seed":11,"file":"clip-11","seconds":6.2,"pitch":182.4,"cut":false,"words":1.0}]}
```
`pitch` is the median in Hz, `cut` says it ended in the middle or ran into the limit, `words` is the share of words heard right (0 to 1).

**`speak`**, up to 5 lines
```json
{"language":"de","names":["Kael","Mira"],"lines":[{"id":"17","text":"...","clip":"<hash>","clipText":"...","seed":1000}]}
{"lines":[{"id":"17","file":"line-17","seconds":3.1,"words":1.0,"heard":"...","tries":1}]}
```

**`mix`**
```json
{"title":"Kapitel 3","album":"...","track":3,"language":"de","items":[{"id":"17","sound":"<hash>","pause":250}]}
{"file":"play","seconds":812.4,"starts":[0.0,3.35]}
```

Sounds are FLAC, one channel, as the model makes them; the mix is made at 48 kHz.

## Where it lies, and who may hear it

The files lie under `BASE_DATA/novel/<story id>/`, named by their hash; a sweep removes the folder of a story that is gone (its person was deleted). The player asks `/studio/pieces/{id}/sound`, `/studio/figures/{id}/clips/{seed}` and `/studio/chapters/{id}/play`, only for the owner.
