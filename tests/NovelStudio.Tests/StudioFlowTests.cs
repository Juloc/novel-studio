using Base.Accounts;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Base.Core;
using Base.Service;
using NovelStudio.Studio;

namespace NovelStudio.Tests;

/// <summary>From a text to an audio play, the door of the worker and what belongs to whom, with a real database.</summary>
public sealed class StudioFlowTests
{
    [Fact]
    public async Task A_text_becomes_an_audio_play_without_a_hand_and_a_change_makes_only_what_it_touches()
    {
        var ai = new StandInAi();
        await using var kit = await StudioKit.StartAsync(ai);
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();

        var labelled = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Voices, Words.AiDone, 7), (labelled.State, labelled.Ai, labelled.Pieces));
        Assert.Equal([ChapterAi.FiguresPurpose, ChapterAi.LabelPurpose, ChapterAi.LabelPurpose, ChapterAi.LabelPurpose], ai.Purposes);       // the thought and the piece where rule and AI differ were asked again, each alone

        var kinds = await kit.WorkAsync();
        Assert.Equal(kinds.OrderBy(k => Array.IndexOf(Words.TaskKinds, k)).Distinct(), kinds.Distinct());
        var view = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Done, 7, 0, 0), (view.State, view.Sounds, view.Unsure, view.WrongSound));
        Assert.Equal(14.0, view.PlaySeconds);
        var pieces = await kit.PiecesAsync(chapter);
        Assert.Equal([0, 1, 0, 1, 1, 0, 2], pieces.Select(p => p.Figure!.Value));       // Kael is named by the text: the rule wins over the AI
        Assert.Equal([0.0, 2.0, 4.0, 6.0, 8.0, 10.0, 12.0], pieces.Select(p => p.PlayStart!.Value));
        Assert.Equal(HttpStatusCode.OK, (await kit.App.Client.SendAsync(kit.App.Get($"/studio/chapters/{chapter}/play", kit.Owner.Token))).StatusCode);

        // a mood that is new: its clip, this sound, the mix; the old play stays until then
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<SetPiece>(), new PieceChange(pieces[1].Id, Mood: "sad"))).Ok);
        Assert.Equal(14.0, (await kit.ReadAsync(chapter)).PlaySeconds);
        Assert.Equal(["clip", "speak", "mix"], await kit.WorkAsync());

        // the same mood and text again change nothing, "again" makes this sound and the mix
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<SetPiece>(), new PieceChange(pieces[1].Id, Mood: "sad"))).Ok);
        Assert.Empty(await kit.WorkAsync());
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<SpeakAgain>(), pieces[3].Id)).Ok);
        Assert.Equal(["speak", "mix"], await kit.WorkAsync());
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<SetPiece>(), new PieceChange(pieces[0].Id, Text: "Der Morgen war blau."))).Ok);
        Assert.Equal(["speak", "mix"], await kit.WorkAsync());

        // a new voice: its clips, its sounds, the mix
        var story = view.Story;
        var mira = (await kit.AsAsync(kit.Owner.Token, kit.Service<ReadFigures>(), story)).Value.Single(f => f.Name == "Mira");
        Assert.Equal(4, mira.Seeds.Count);
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<SetVoice>(), new VoiceChange(mira.Id, "A bright young voice."))).Ok);
        var again = await kit.WorkAsync();
        Assert.Equal("mix", again[^1]);
        Assert.True(again.Count(k => k == "clip") >= 2);
        Assert.Equal(Words.Done, (await kit.ReadAsync(chapter)).State);

        // the AI again: what a person set stays
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<RestartAi>(), chapter)).Ok);
        await kit.RunJobsAsync();
        Assert.Equal("sad", (await kit.PiecesAsync(chapter))[1].Mood);
    }

    [Fact]
    public async Task A_mood_clip_that_sounds_like_another_person_is_made_again()
    {
        await using var kit = await StudioKit.StartAsync(new StandInAi());
        // calm clips of nearly one pitch, so that one mood pitch fits every figure; every clip of the first round of a mood far too high
        var rounds = new Dictionary<string, int>();
        kit.ClipPitch = (input, i, _) =>
        {
            var mood = input.GetProperty("mood").GetString()!;
            if (mood == Words.Calm) return 100.0 + i;
            if (i == 0) rounds[mood + input.GetProperty("description").GetString()] = rounds.GetValueOrDefault(mood + input.GetProperty("description").GetString()) + 1;
            return rounds[mood + input.GetProperty("description").GetString()] == 1 ? 480 : 110;
        };
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();
        await kit.WorkAsync();

        Assert.Equal(Words.Done, (await kit.ReadAsync(chapter)).State);
        var moods = MoodInputs(kit).GroupBy(Key).ToList();
        Assert.NotEmpty(moods);
        Assert.All(moods, m => Assert.Equal(2, m.Count()));
        Assert.All(moods, m => Assert.Equal(6, m.SelectMany(Seeds).Distinct().Count()));
        // the lines of a mood are spoken with the clip of that mood, so with its sentence
        Assert.Contains(SpokenLines(kit), l => l.GetProperty("clipText").GetString() == Voices.ClipText("de", "glad"));
    }

    [Fact]
    public async Task Where_no_mood_clip_is_the_same_person_the_calm_clip_speaks_and_the_chapter_is_finished()
    {
        await using var kit = await StudioKit.StartAsync(new StandInAi());
        kit.ClipPitch = (input, i, _) => input.GetProperty("mood").GetString() == Words.Calm ? 100.0 + 40 * i : 480;
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();
        await kit.WorkAsync();

        Assert.Equal(Words.Done, (await kit.ReadAsync(chapter)).State);
        Assert.All(MoodInputs(kit).GroupBy(Key), m => Assert.Equal((Voices.MoodRounds, Voices.MoodClips), (m.Count(), m.SelectMany(Seeds).Distinct().Count())));
        Assert.All(SpokenLines(kit), l => Assert.Equal(Voices.ClipText("de", Words.Calm), l.GetProperty("clipText").GetString()));
        var calm = await kit.SqlAsync<long>("select count(*) from voice_clips v join figures f on f.id = v.figure_id where v.mood = 'calm' and v.seed = f.seed and v.hash = any($1)",
            (object)SpokenLines(kit).Select(l => l.GetProperty("clip").GetString()!).Distinct().ToArray());
        Assert.Equal(SpokenLines(kit).Select(l => l.GetProperty("clip").GetString()).Distinct().Count(), (int)calm);
        Assert.Empty(await kit.WorkAsync());
    }

    [Fact]
    public async Task A_clip_of_the_chosen_seed_made_before_is_used_when_it_passes()
    {
        await using var kit = await StudioKit.StartAsync(new StandInAi());
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();
        await kit.WorkAsync();
        var story = (await kit.ReadAsync(chapter)).Story;
        var mira = (await kit.AsAsync(kit.Owner.Token, kit.Service<ReadFigures>(), story)).Value.Single(f => f.Name == "Mira");

        // what an earlier version made: one clip of this mood, with the chosen seed
        var hash = Voices.ClipHash("de", mira.Voice, "sad", mira.Seed!.Value);
        var file = kit.Service<StudioFiles>().Sound(story, hash);
        await File.WriteAllBytesAsync(file, "fLaC"u8.ToArray(), TestContext.Current.CancellationToken);
        await kit.SqlAsync("insert into sounds (story_id, hash, seconds, words, heard) values ($1, $2, 6, 1, '')", story, hash);
        await kit.SqlAsync("insert into voice_clips (figure_id, hash, mood, seed, seconds, pitch, cut, words) values ($1, $2, 'sad', $3, 6, $4, false, 1)",
            mira.Id, hash, mira.Seed.Value, mira.Seeds.Single(c => c.Seed == mira.Seed).Pitch);
        var piece = (await kit.PiecesAsync(chapter))[1];

        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<SetPiece>(), new PieceChange(piece.Id, Mood: "sad"))).Ok);
        Assert.Equal(["speak", "mix"], await kit.WorkAsync());
    }

    private static IEnumerable<JsonElement> MoodInputs(StudioKit kit) => kit.Inputs.Where(i => i.TryGetProperty("mood", out var m) && m.GetString() != Words.Calm);
    private static IEnumerable<JsonElement> SpokenLines(StudioKit kit) => kit.Inputs.Where(i => i.TryGetProperty("lines", out _)).SelectMany(i => i.GetProperty("lines").EnumerateArray());
    private static (string, string) Key(JsonElement input) => (input.GetProperty("description").GetString()!, input.GetProperty("mood").GetString()!);
    private static IEnumerable<int> Seeds(JsonElement input) => input.GetProperty("seeds").EnumerateArray().Select(s => s.GetInt32());

    [Fact]
    public async Task With_the_AI_off_the_chapter_still_becomes_a_play_spoken_by_the_narrator()
    {
        await using var kit = await StudioKit.StartAsync();          // the real one: a new person has the AI off
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();
        await kit.WorkAsync();

        var view = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Done, Words.AiOff, "ai_off", 7), (view.State, view.Ai, view.AiNote, view.Sounds));
        Assert.True(view.Unsure > 0);
        Assert.All(await kit.PiecesAsync(chapter), p => Assert.Equal(0, p.Figure));
    }

    [Fact]
    public async Task A_stopped_order_lets_the_chapter_go_on_with_the_rules()
    {
        await using var kit = await StudioKit.StartAsync(new StandInAi { Stopped = true });
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();
        var view = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Voices, Words.AiStopped), (view.State, view.Ai));
    }

    [Fact]
    public async Task An_AI_that_is_used_up_puts_the_job_off_without_counting_the_try()
    {
        await using var kit = await StudioKit.StartAsync(new StandInAi { UsedUp = true });
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();
        Assert.Equal(Words.Figures, (await kit.ReadAsync(chapter)).State);
        Assert.Equal(1L, await kit.SqlAsync<long>("select count(*) from jobs where kind = 'novel.figures' and state = 'waiting' and tries = 0 and run_after > now() + interval '50 minutes'"));
    }

    [Fact]
    public async Task The_door_answers_only_a_key_that_holds_and_a_task_only_its_lease()
    {
        await using var kit = await StudioKit.StartAsync();
        await kit.CreateAsync();
        await kit.RunJobsAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await kit.TakeAsync("")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await kit.TakeAsync(ConnectRules.NewKey())).StatusCode);
        // a connected app without the right to speak
        Assert.Equal(HttpStatusCode.Unauthorized, (await kit.TakeAsync((await kit.ConnectAsync(47801, "tools")).Key)).StatusCode);
        var task = await (await kit.TakeAsync()).Content.ReadFromJsonAsync<JsonElement>();
        var id = task.GetProperty("id").GetGuid();
        Assert.Equal("clip", task.GetProperty("kind").GetString());

        Assert.Equal((HttpStatusCode)410, (await kit.DoorAsync(HttpMethod.Post, $"/tasks/{Guid.NewGuid()}/alive")).StatusCode);
        Assert.Equal((HttpStatusCode)410, (await kit.DoorAsync(HttpMethod.Put, $"/tasks/{Guid.NewGuid()}/files/clip-1", StudioKit.Audio(false))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await kit.DoorAsync(HttpMethod.Put, $"/tasks/{id}/files/..%5Cx", StudioKit.Audio(false))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await kit.DoorAsync(HttpMethod.Put, $"/tasks/{id}/files/Clip.flac", StudioKit.Audio(false))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await kit.DoorAsync(HttpMethod.Put, $"/tasks/{id}/files/clip-1", StudioKit.Audio(true))).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await kit.DoorAsync(HttpMethod.Put, $"/tasks/{id}/files/clip-1", StudioKit.Audio(false, (int)PutTaskFile.MostSoundBytes + 1))).StatusCode);
        var files = kit.Service<StudioFiles>();
        Assert.Empty(Directory.Exists(files.Tasks) ? Directory.GetFiles(files.Tasks, "*", SearchOption.AllDirectories) : []);
        // done without the files
        var seeds = task.GetProperty("input").GetProperty("seeds").EnumerateArray().Select(s => s.GetInt32());
        var output = new { output = new { clips = seeds.Select(s => new { seed = s, file = $"clip-{s}", seconds = 6.0, pitch = 100.0, cut = false, words = 1.0 }) } };
        Assert.Equal(HttpStatusCode.Conflict, (await kit.DoorAsync(HttpMethod.Post, $"/tasks/{id}/done", JsonContent.Create(output))).StatusCode);

        // the lease runs out: the old holder is refused and the task is given out again under a new id
        await kit.SqlAsync("update worker_tasks set lease_until = now() - interval '1 second' where lease = $1", id);
        Assert.Equal((HttpStatusCode)410, (await kit.DoorAsync(HttpMethod.Post, $"/tasks/{id}/alive")).StatusCode);
        Assert.Equal((HttpStatusCode)410, (await kit.DoorAsync(HttpMethod.Put, $"/tasks/{id}/files/clip-1", StudioKit.Audio(false))).StatusCode);
        var next = await (await kit.TakeAsync()).Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEqual(id, next.GetProperty("id").GetGuid());
        Assert.Equal((HttpStatusCode)410, (await kit.DoorAsync(HttpMethod.Post, $"/tasks/{id}/failed", JsonContent.Create(new { code = "x", message = "y" }))).StatusCode);

        // taken back, it opens nothing
        await kit.SqlAsync("update connected_apps set revoked_at = now()");
        Assert.Equal(HttpStatusCode.Unauthorized, (await kit.TakeAsync()).StatusCode);
    }

    [Fact]
    public async Task Another_person_reads_and_changes_nothing_and_deleting_the_owner_deletes_all()
    {
        await using var kit = await StudioKit.StartAsync(new StandInAi());
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();
        await kit.WorkAsync();
        var piece = (await kit.PiecesAsync(chapter))[0];
        var story = (await kit.ReadAsync(chapter)).Story;
        var figure = (await kit.AsAsync(kit.Owner.Token, kit.Service<ReadFigures>(), story)).Value[1];
        var other = await kit.App.AddPersonAsync("Test Other", "member");

        Assert.Equal("not_found", (await kit.AsAsync(other.Token, kit.Service<ReadChapter>(), chapter)).Error!.Code);
        Assert.Equal("not_found", (await kit.AsAsync(other.Token, kit.Service<ReadPieces>(), new PiecesQuery(chapter))).Error!.Code);
        Assert.Equal("not_found", (await kit.AsAsync(other.Token, kit.Service<ReadFigures>(), story)).Error!.Code);
        Assert.Empty((await kit.AsAsync(other.Token, kit.Service<ReadChapters>(), new ChaptersQuery())).Value);
        Assert.Equal("not_found", (await kit.AsAsync(other.Token, kit.Service<SetPiece>(), new PieceChange(piece.Id, Mood: "sad"))).Error!.Code);
        Assert.Equal("not_found", (await kit.AsAsync(other.Token, kit.Service<SpeakAgain>(), piece.Id)).Error!.Code);
        Assert.Equal("not_found", (await kit.AsAsync(other.Token, kit.Service<RestartAi>(), chapter)).Error!.Code);
        Assert.Equal("not_found", (await kit.AsAsync(other.Token, kit.Service<ChooseClip>(), new ClipChoice(figure.Id, figure.Seed!.Value))).Error!.Code);
        Assert.Equal("not_found", (await kit.AsAsync(other.Token, kit.Service<SetVoice>(), new VoiceChange(figure.Id, "x"))).Error!.Code);
        Assert.Equal("not_found", (await kit.AsAsync(other.Token, kit.Service<CreateChapter>(), new NewChapter("t", "Text.", Story: story))).Error!.Code);
        foreach (var url in new[] { $"/studio/pieces/{piece.Id}/sound", $"/studio/chapters/{chapter}/play", $"/studio/figures/{figure.Id}/clips/{figure.Seed}" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await kit.App.Client.SendAsync(kit.App.Get(url, other.Token))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await kit.App.Client.SendAsync(kit.App.Get(url, kit.Owner.Token))).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await kit.App.Client.GetAsync(url)).StatusCode);
        }

        await kit.SqlAsync("delete from users where id = $1", kit.Owner.Id);
        foreach (var table in new[] { "stories", "chapters", "figures", "pieces", "sounds", "voice_clips", "plays", "worker_tasks" })
            Assert.Equal(0L, await kit.SqlAsync<long>($"select count(*) from {table}"));
        var folder = kit.Service<StudioFiles>().Story(story);
        Assert.True(Directory.Exists(folder));
        await SweepAsync(kit);
        Assert.False(Directory.Exists(folder));
    }

    private static Task SweepAsync(StudioKit kit) =>
        Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<StudioSweep>(kit.App.App.Services).SweepAsync(TestContext.Current.CancellationToken);
}
