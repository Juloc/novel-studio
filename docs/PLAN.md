# Plan (2026-12-22)

What the app does is decided in [SCOPE.md](SCOPE.md); where the two differ, SCOPE.md counts.

## The idea

**From a chapter to an episode.** Someone reads a light novel that has no anime, or whose anime stopped. Novel Studio makes an episode of the next chapter:
each figure has a face and a voice that stay the same over all chapters, and the evening's chapter can be heard or watched on the sofa.

- **It is:** a voiced visual novel. The words of the book, spoken with divided roles, in front of still pictures with a moving camera.
- **It is not:** drawn animation or AI video, a reader (Jularr has one). It translates only when it gets nothing but the original.

**The heart is the script.** A chapter becomes a list of pieces: narration, speech or thought, with speaker, mood and place. Sound and picture are made from it.
If the script is right, simple pictures are enough; if it is wrong, the best picture does not help. That is where the prototype is weakest.

**Three levels, each useful by itself:**
1. **Audio play:** the script with voices. Needs no pictures, so it works for every book at once.
2. **Scenes:** figures and places are added. The work per book is one sheet per main figure and one picture per place.
3. **Episode:** a finished video that every device can play.

## Its place in the family

**An own app on base, connected to Jularr, not a part of Jularr** (decided 2026-12-22).

- Jularr is moving onto base page by page; a second large topic inside it would slow both down.
- Making episodes is a workshop (script, cast, waiting for sound), watching is the media library. Those are two different things.
- An app works without the others (CODE-01): Novel Studio also takes an EPUB or a text by itself.

| Who | Does |
|---|---|
| Jularr | has the book, translates it, plays the finished episode |
| Novel Studio | universe, script, voices, music, scenes, audio play and video |
| `ai` | the only way to a language model (AI-01) |
| base | sign-in, look, settings, notifications |

**The connection, in two steps**
1. **Without a change in Jularr:** Novel Studio writes the finished episode as a video with subtitles into a media folder; Jularr shows it like a series. It then plays on the web, the phone and the TV, with "continue watching", and a slow TV has nothing to calculate. Read in Jularr's code, not tried: the scan does not place a series no catalogue knows, but a title can be created by hand; once its first file is assigned, later files in the same folder follow by themselves. The folder needs a title of its own ("... (Novel Studio)"), or the scan could take it for the real anime.
2. **Later, small:** Jularr gives a translated chapter through a door (`ApiDoor`, a key), and a light novel gets "Make an episode" and "Watch".

Jularr's decision of 20 October 2026 (the device speaks, no speech made on the server) is about reading aloud in its reader and stays as it is. Novel Studio makes its sound beforehand, on its own server.

## How it is built

- .NET on base, PostgreSQL, one container. The Python code is not carried over, only its ideas (INVENTORY.md).
- **Script:** our own code cuts each paragraph into pieces at the quotation marks. The AI gets numbered pieces and answers only with labels (speaker, mood, place). It never writes text, so nothing can be missing or invented. Unsure pieces are marked for the person.
- **Voices:** see SCOPE.md. Supertonic 3 stays the simple voice without a graphics card; its makers have a C# example (MIT) on ONNX Runtime, a package base already ships in its OCR module. German is in its list of languages. *To check: that it sounds the same as in the prototype.* The makers' example now loads the model from an archive account, so we keep a copy of the files with their hashes. The model's licence (OpenRAIL-M) forbids certain uses, among them imitating real people without consent.
- **Video:** ffmpeg, which Jularr's image already carries.
- **Work in the background:** a chapter is made as a job, sentence by sentence, and can go on after a restart. Base's bell says when it is done.
- **Data:** series; figure (name, other names, role, voice, sheet); place (name, picture); chapter; piece (number, kind, speaker, mood, place, text); sound (hash); episode.
- **Pages:** series, series with chapters and cast, script, player. The look is shown to the owner before it is built.

**What Jularr reads:** the layout, tags and codec of an audio play stand in Jularr's `docs/plans/audiobooks.md` (branch `dev`), section "The contract with Novel Studio". In short: M4B with AAC-LC and the index in front, one file per volume with chapters or one per chapter with rising track numbers, genre `Hörspiel`, written as `.partial` and renamed when done. A file per chapter becomes a part of the volume; a link to the exact chapter of the e-book is not planned there and is looked at again before step 5.

## Steps

Changed on 2026-12-22: first the shortest whole way through the app, then the rest. How it works in detail: [PIPELINE.md](PIPELINE.md).

| | What | Done when |
|---|---|---|
| 0 | Repository, inventory, base skeleton, voices picked by ear | done |
| 1 | **Text in, audio play out:** one button, everything by itself; the worker on the PC; listening in the app; the editor for speaker, mood and text | a pasted chapter becomes an audio play without a hand; at least 95 of 100 pieces have the right speaker and no word is lost |
| 2 | Universe: figures over many chapters and volumes, glossary with pronunciation, translation, files (EPUB), voice studio (words, sliders, own clip) | the second volume adds only what is new |
| 3 | Music and sounds, the audio play in Jularr | a whole chapter is heard in Jularr |
| 4 | Pictures, clicking through, video | an episode plays in the browser and on the TV |
| 5 | Orders, limits, the button in Jularr, new chapters by themselves | a volume is ordered from Jularr and stops at the limit |

The first finished version is after step 5. Every new kind of page is shown to the owner as a picture before a release.

## Not now

See the end of [SCOPE.md](SCOPE.md).
