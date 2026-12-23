# Scope (2026-12-22)

Gone through with the owner point by point on 21 and 22 December. Everything here is **decided** unless it says *to try* or *proposed*.

## What it is

**One button:** text in, episode out. The AI and fixed code do all of the work, the editor is for improving, and everything can also be done by hand.

An own app on base that turns light novel chapters into voiced visual novels. It works alone. Jularr uses it through an interface; it is not a part of Jularr.

- **In Jularr:** a button (chapter, volume or whole work), the state of the order, playing the result. Nothing is edited there.
- **In Novel Studio:** everything else.

The first finished version has all of the parts below: audio play, video and clicking through by oneself.

## The parts

1. **Text.** From the person's own files or from Jularr: the original, a translation, or both. Jularr always sends the original, and the translation when there is one.
   - The AI understands the scenes from the original when it has it, so mistakes of a translation do not get into them.
   - With both, exactly the translation is spoken. A mistake the AI finds is marked, the person decides.
   - With only the original, the order asks: translate into German (with the names and terms of the universe), or an episode in the original language.
2. **Universe**, made once per story world: figures with other names, role, looks and way of speaking; places; glossary with pronunciation; picture style; voices; music. It is made by itself and used at once; the person can look it over and change it at any time (changed on 2026-12-22, before that it had to be released first).
   - **A new volume** adds only what is new or changed (a figure looks different from volume 5 on). The person can see just the differences. Finished episodes stay as they are.
3. **Script** per chapter: our code cuts the text into numbered pieces, the AI only says speaker, mood, place and sounds. Unsure pieces are marked, nothing waits for them. Only new figures wait for the person, to be looked at and corrected first; a switch turns that off.
4. **Voices:** the AI designs one for every figure. The person listens and can roll again, describe it in words, move sliders (speed, pitch, loudness), or give an audio clip. The mood can be set for a single sentence, and only that one is spoken again.
5. **Pictures:** figures in several poses before drawn places, used again and again, and a few own pictures per chapter for the most important moments. Own pictures can be uploaded.
6. **Music and sounds:** music by a free model on the PC, once per universe, a few pieces per mood. Sounds from a free collection first; what is missing the PC makes once and adds to the collection. Own ones can be uploaded.
7. **Results:** an audio play with chapters, a video with subtitles for the TV, and clicking through sentence by sentence in the browser.
8. **Orders and limits:** chapters per person and week, and one limit on the AI use of everybody. The expected use is shown before the start. A job stops at the limit and goes on later; nothing is made twice.
   - New chapters: by button; "make automatically" can be switched on per story and counts towards the limit.
9. **Rights:** whoever may see the book may see and hear the episode. The universe is changed by the person who made it and by admins; others order chapters and report mistakes.

## Which AI for what

The rule of the owner: **best quality, no extra costs.** Everything goes through the app `ai` (AI-01), except what runs on the PC.

| For | Who |
|---|---|
| Universe | Claude |
| Script | the free models of OpenRouter if the proof is good enough, else Claude (*to try*) |
| Pictures | Codex, within the plan. No picture model at OpenRouter is free |
| Voices | the PC with Qwen3-TTS; the free voices of OpenRouter were not heard yet |
| Music, missing sounds | the PC |

- Paid voices are only used when somebody switches them on.
- A figure stays with one source of voice, so it always sounds the same.
- When only weaker voices can run, the app says so.
- With a model on the net the text leaves the house. The app says that where it is chosen.

Looked up on 2026-12-21: OpenRouter lists 52 speech models, three of them free (`fish-audio/s3-pro:free`, `fish-audio/s2.1-pro-free:free`, `heygen/heygen-voice-1-turbo:free`); its guide names copying a voice from a clip for some. Nothing about making speech was found in the guides of Claude and Codex. By OpenAI's pricing page a picture uses a Codex plan 3 to 5 times faster than text.

## Voices, music and sounds on the PC

A small **worker** in its own container takes jobs while the PC is on. It is Python, kept apart like the Codex container of `ai`.

- **Qwen3-TTS** (Apache 2.0, German) makes the voices: the owner's choice by ear on 2026-12-22, far ahead of the others, in pronunciation too. *VoiceDesign* makes a voice from a description, *Base* copies one from a short clip.
  - Not good yet in the first try: a glad voice came out squeaky, an old woman did not sound old. So a designed voice is always a proposal with several variants to choose from.
  - Second try: for the glad voice he took the one described as natural, medium pitch and understated. For the old woman he took a new roll of the *same* description out of 20 more, so rolling again matters as much as the words. A model that estimates age did not find any of them older than the one before; it is no judge, only a rough sieve.
  - Whether a figure stays the same person with one clip per mood is judged by ear; numbers did not tell it.
  - Wording of a voice, by measured pitch only (one figure each, not judged by ear): strong words worked ("very old, 85, deep, rough, creaky"), mild ones did not; saying what a voice should *not* be ("not high-pitched") did not lower it. The language of the description made no visible difference.
  - Several sentences in one call: 5 at once took 2.0 s for a second of sound, one alone 8.1 s. 13 at once do not fit on a 16 GB card. The length of an answer needs a limit, because VoiceDesign once did not stop by itself.
- **Supertonic 3** only as the simple voice without a graphics card. Chatterbox is out: weaker, and by its own README no longer maintained since August 2026.
- **ACE-Step 1.5** (MIT) for music, **MOSS-SoundEffect 2.0** (Apache 2.0) for sounds. Heard by the owner on 2026-12-22: not outstanding, but okay. They stay, and may get better later.
  - ACE-Step ran without its planner model, both together did not fit on the card. Its pieces fade out, so a loop can have a hole of about two seconds: cut the quiet end before looping.
  - MOSS starts or ends some sounds with silence: cut it.

| Model | Time | Graphics memory | Weights |
|---|---|---|---|
| Qwen3-TTS Base, 5 sentences at once | 2.0 s for a second of sound | 7.7 GiB | 4.5 GB, VoiceDesign another 4.5 GB |
| ACE-Step 1.5 Turbo | 0.08 s for a second of music | 7.3 GiB | about 6 GB |
| MOSS-SoundEffect 2.0 | 45 to 68 s for a sound | 11.6 GiB | 11.2 GB |

Measured on 2026-12-22 on a PC whose processor was fully busy with other work; a calm PC was not measured. The models run one after another, never together.

- Collections: Kenney (public domain); Freesound, licence checked for every sound.

A copied voice belongs to a person: only the own voice, or one whose owner agreed. The app asks for that when a clip is uploaded.

## What base and `ai` still lack

Read in the code of `ai` (0.6.0-dev.9) and base (2.0.1-dev.67) on 2026-12-21. These parts belong there, not here (C-14).

| Needed | State |
|---|---|
| Text by Claude, Codex, OpenRouter; token budgets per app and person | there |
| Pictures | being built on `dev` of `ai` (2026-12-22), switched off per app, not tried end to end yet |
| Speech | the same |
| One model per task | missing; `HubAi` has one model for the whole app |
| More calls a day | there since base 2.0.1-dev.70: large orders (`AiOrders`), once an administrator allows them |
| Long answers | 5 minutes inside an order |
| Local models | missing, later |

## Not now

Drawn animation, AI video, lip movement, Japanese sound with German subtitles, episodes made in English from a German text, sharing outside the family.
