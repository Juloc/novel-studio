# The prototype, checked (2026-12-21)

A Python server without a framework (about 34 kB with its scripts) and a plain JavaScript interface (about 108 kB), written by GPT in one day. It runs. It is not in this repository.
Checked by reading the code, starting it with an empty test library, opening the library, import and player pages, and running the two measurements below.

## What it does today

1. A chapter is pasted or loaded as a text file. Japanese goes through TranslateGemma in Ollama, paragraph by paragraph.
2. Rules in the browser (`Web/regie.js`, `localScript`) guess who speaks. An AI can then correct speaker, mood and place.
3. The result is a script in plain text: `@Place | Scene`, `!Effect`, `Name: [mood] text`. It can be edited.
4. Voices are made on the server: Supertonic 3 (ten voices) or Piper (German). Each sentence is kept under the hash of its text and voice.
5. The player shows a background and up to two figures. A figure is a sheet of four poses; the camera moves between them.

It is a **visual novel with voices**, not an animated film. Nothing is drawn or animated by the program.

## Measured

**Who speaks (rules, German).** An invented page of ten paragraphs in ordinary German book style, seven of them with speech, three figures: **two of seven** got the right speaker.
- `„Niemals!“, rief Mira.` went to Tomas. The rule looks for "sagte", "rief" only in the paragraph *after* the speech (the Japanese habit), otherwise it takes turns between two people.
- A third person in the scene is never found by taking turns.
- Speech and narration in one paragraph are not separated: Tomas's voice also says "sagte Tomas, ohne aufzusehen".

The AI step cannot repair the last point: it may change the speaker of a paragraph, not split it. In the economy mode it sees only the first 48 characters of each. How well it does otherwise was not measured (Ollama was not running).

**Speed of the voices** (Ryzen 5 3600, processor only, a busy machine): Supertonic needs 5.0 to 7.4 s for 6.4 to 7.3 s of speech, so about as long as it speaks. Piper needs 1.6 s for 7.1 s.

## Worth keeping

| Part | Why |
|---|---|
| The idea of a script between text and picture | It is the real product: everything else (sound, picture, video) is made from it and can be made again |
| Look and camera of the player (`Web/Kino.html`) | Looks good: two figures, the speaker in front, subtitles, slow movement |
| Sheet of 2 × 2 poses and its prompt | One picture per figure keeps face and clothes the same in every chapter |
| Supertonic 3 with the clean-up of the sound (`Klang.py`) | Ten German voices without a graphics card; how good they sound is for the owner to judge |
| Keeping each sentence under its hash | Only changed sentences are made again |
| "AI only labels, the text stays" as the economy mode's idea | Cheap, and nothing can be left out or invented |

## Not worth keeping

| Part | Why |
|---|---|
| Python server, no sign-in, one user, one tab | The family has base for that. Two open tabs overwrite each other: the whole library is one JSON value |
| Six ways to reach an AI (Ollama, Codex CLI, Claude CLI, Claude API, OpenRouter, none) | The family has one door, the app `ai` (AI-01) |
| Own translation | Jularr already translates books and light novels, and imports them |
| `Lichtspiel.html`, 45 MB | Book text, pictures and sound of the demo in one file, and the server does not run without it |
| Names of one particular novel in the code | Fixed pronunciations in `Stimmen.py`, poses bound to line numbers in `Kino.html`, spelling repairs in `regie.js` |
| Sound made while watching | The voices are about as fast as speech, so there is no reserve on a slower machine; it is better made before |

Also: no tests, `ollama:latest` without a version. Docker was not tried.
