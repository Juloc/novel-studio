# Novel Studio

Paste a chapter of a novel, press one button, and listen to it as an audio play: the narrator tells the story, every figure speaks with a voice of their own.

## What you get

- **One button.** Paste the text or drop a text file. Finding the figures, giving them voices and speaking the sentences run by themselves.
- **You see where it is.** Each step shows its progress, and what it is waiting for is said in plain words.
- **Listen and follow.** Play it in the browser, jump to any sentence, or download it for the phone.
- **Improve what you like.** Change who says a sentence, its mood or its words. Only that sentence is spoken again.
- **Voices you choose.** Listen to the samples of each figure and pick one, or describe the voice in words.
- **Works without AI too.** Then the narrator reads everything, and you give the sentences to figures yourself.

The sound is made on a PC with a graphics card that runs the speaking program; you download it under Settings, "Speaking program", open it and allow the connection in the browser. For the AI, connect one in the settings. Without the PC, a chapter waits; without the AI, it is read by the narrator.

## Install

You need Docker with Compose. In the folder of this repository:

```bash
docker compose up -d --build
```

```bash
docker compose logs app
```

Open `http://localhost:8080`, enter the setup code from the log and create the first account. The guided setup then leads you through the rest.

**Update:** get the new version of the repository and run `docker compose up -d --build` again.

**Backup:** everything worth keeping is in the two volumes `db` and `data`.

## More

- [docs/SCOPE.md](docs/SCOPE.md): what it does and what it leaves to other apps
- [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md): working on Novel Studio
- [CHANGELOG.md](CHANGELOG.md)
