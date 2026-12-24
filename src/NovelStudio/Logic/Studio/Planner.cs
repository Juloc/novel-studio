using System.Text.Json;
using Base.Core;
using Base.Data;

namespace NovelStudio.Studio;

/// <summary>
/// Looks at what a labelled chapter still lacks and makes exactly those tasks (PIPELINE "4" to "6"): clips of the figures and moods used, then sounds, then the mix. Everything is known by the hash
/// of what made it, so nothing is made twice; a task whose result nobody wants any more is deleted (the worker is told "gone"). It runs after every change and every finished task, in the caller's transaction.
/// </summary>
internal static class Planner
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Task_(Guid Id, string Kind, Guid Chapter, string[] Hashes, string State, int Failures);

    /// <summary>Plans every labelled chapter of the story; with <paramref name="only"/> that one.</summary>
    public static async Task AdvanceAsync(SqlTx tx, Guid story, CancellationToken ct, Guid? only = null)
    {
        if (!await StudioStore.LockAsync(tx, story, ct)) return;
        var head = (await tx.QueryAsync("select title, language from stories where id = $1", static r => (Title: r.GetString(0), Language: r.GetString(1)), ct, story))[0];
        var figures = await StudioStore.FiguresAsync(tx, story, ct);
        await PickClipsAsync(tx, figures, head.Language, ct);

        var chapters = await tx.QueryAsync("""
            select c.id, c.number, c.title, p.hash from chapters c left join plays p on p.id = c.play_id
            where c.story_id = $1 and c.labelled and ($2::uuid is null or c.id = $2) order by c.number
            """, static r => (Id: r.GetGuid(0), Number: r.GetInt32(1), Title: r.GetString(2), Play: r.IsDBNull(3) ? null : r.GetString(3)), ct, story, only);
        foreach (var chapter in chapters) await ChapterAsync(tx, story, head, chapter, figures, ct);
    }

    // a figure whose four calm clips are all there gets its voice
    private static async Task PickClipsAsync(SqlTx tx, List<Figure> figures, string language, CancellationToken ct)
    {
        for (var i = 0; i < figures.Count; i++)
        {
            var figure = figures[i];
            if (figure.Seed is not null) continue;
            var hashes = Voices.Seeds(figure.Id, figure.Voice).Select(s => Voices.ClipHash(language, figure.Voice, Words.Calm, s)).ToArray();
            var clips = await tx.QueryAsync("select seed, seconds, pitch, cut, words from voice_clips where figure_id = $1 and hash = any($2)",
                static r => new ClipResult(r.GetInt32(0), r.GetDouble(1), r.GetDouble(2), r.GetBoolean(3), r.GetDouble(4)), ct, figure.Id, hashes);
            if (clips.Count < hashes.Length) continue;
            var chosen = Voices.Choose(clips, figure.Sex, figure.Age, Voices.ClipText(language, Words.Calm));
            await tx.ExecAsync("update figures set seed = $2 where id = $1", ct, figure.Id, chosen.Seed);
            figures[i] = figure with { Seed = chosen.Seed };
        }
    }

    private static async Task ChapterAsync(SqlTx tx, Guid story, (string Title, string Language) head, (Guid Id, int Number, string Title, string? Play) chapter,
        List<Figure> figures, CancellationToken ct)
    {
        var pieces = await StudioStore.PiecesAsync(tx, chapter.Id, ct);
        var byId = figures.ToDictionary(f => f.Id);
        var narrator = figures.First(f => f.Number == 0);
        var language = head.Language;

        // the clips this chapter needs: (figure, mood)
        var needed = pieces.Select(p => (Figure: p.FigureId is { } f && byId.ContainsKey(f) ? f : narrator.Id, p.Mood)).Distinct().ToList();

        // what a clip task may still make: calm with the four seeds, any mood with the seeds of every round
        var validClips = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in figures)
        {
            foreach (var s in Voices.Seeds(f.Id, f.Voice)) validClips.Add(Voices.ClipHash(language, f.Voice, Words.Calm, s));
            if (f.Seed is { } chosen)
                foreach (var mood in Words.Moods.Where(m => m != Words.Calm))
                    foreach (var round in MoodRounds(f, chosen, mood, language)) validClips.UnionWith(round.Select(c => c.Hash));
        }

        var tasks = await tx.QueryAsync("select id, kind, chapter_id, hashes, state, failures from worker_tasks where story_id = $1",
            static r => new Task_(r.GetGuid(0), r.GetString(1), r.GetGuid(2), r.GetFieldValue<string[]>(3), r.GetString(4), r.GetInt32(5)), ct, story);
        var making = tasks.Where(t => t.Kind == Words.Clip && t.Hashes.All(validClips.Contains)).SelectMany(t => t.Hashes).ToHashSet(StringComparer.Ordinal);

        var (clips, open) = await ClipsAsync(tx, needed, byId, language, making, ct);

        // the sound each piece should have
        var wanted = new Dictionary<Guid, (string? Hash, string Clip, string ClipMood, Guid Figure)>();
        foreach (var p in pieces)
        {
            var figure = p.FigureId is { } f && byId.ContainsKey(f) ? f : narrator.Id;
            var clip = clips.TryGetValue((figure, p.Mood), out var found) ? found : default;
            var hash = clip.Hash is null ? null : Voices.SoundHash(language, p.Body, clip.Hash, p.Roll);
            wanted[p.Id] = (hash, clip.Hash ?? "", clip.Mood ?? "", figure);
            if (hash != p.Sound) await tx.ExecAsync("update pieces set sound = $2 where id = $1", ct, p.Id, hash);
        }

        var all = clips.Values.Select(c => c.Hash).Concat(wanted.Values.Select(w => w.Hash).OfType<string>()).Distinct().ToArray();
        var have = (await tx.QueryAsync("select hash from sounds where story_id = $1 and hash = any($2)", static r => r.GetString(0), ct, story, all)).ToHashSet(StringComparer.Ordinal);

        var complete = pieces.Count > 0 && pieces.All(p => wanted[p.Id].Hash is { } h && have.Contains(h));
        string? mixHash = null;
        object[]? items = null;
        if (complete)
        {
            var made = pieces.Select((p, i) => new { id = p.Id.ToString("N"), sound = wanted[p.Id].Hash!, pause = Voices.Pause(p, i + 1 < pieces.Count ? pieces[i + 1] : null) }).ToArray();
            mixHash = Voices.Hash(["mix", Voices.Engine, language, chapter.Title, head.Title, chapter.Number.ToString(), .. made.Select(x => x.id + " " + x.sound + " " + x.pause)]);
            items = [.. made];
        }

        // drop what nobody wants any more
        var wantedSounds = wanted.Values.Select(w => w.Hash).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var drop = tasks.Where(t => t.Kind switch
        {
            Words.Translate => false,          // of a chapter that is not split yet (PcTranslation)
            Words.Clip => !t.Hashes.All(validClips.Contains),
            Words.Speak => t.Chapter == chapter.Id && !t.Hashes.All(wantedSounds.Contains),
            _ => t.Chapter == chapter.Id && t.Hashes[0] != mixHash,
        }).ToList();
        if (drop.Count > 0)
        {
            await tx.ExecAsync("delete from worker_tasks where id = any($1)", ct, drop.Select(t => t.Id).ToArray());
            tasks = [.. tasks.Except(drop)];
        }
        var planned = tasks.SelectMany(t => t.Hashes).ToHashSet(StringComparer.Ordinal);

        // voices: the calm clip in four seeds first, the other moods once a voice is chosen, round after round
        foreach (var figureId in needed.Select(n => n.Figure).Distinct())
        {
            var f = byId[figureId];
            if (f.Seed is null)
            {
                var seeds = Voices.Seeds(f.Id, f.Voice);
                var hashes = seeds.Select(s => Voices.ClipHash(language, f.Voice, Words.Calm, s)).ToArray();
                if (!hashes.Any(planned.Contains)) await ClipTaskAsync(tx, story, chapter.Id, language, f, Words.Calm, seeds, hashes, planned, ct);
                continue;
            }
            foreach (var mood in needed.Where(n => n.Figure == figureId).Select(n => n.Mood))
            {
                if (clips.TryGetValue((figureId, mood), out var clip))
                {
                    // a calm clip whose sound is gone is made again; a mood clip is only chosen from what is there
                    if (mood == Words.Calm && !have.Contains(clip.Hash) && !planned.Contains(clip.Hash))
                        await ClipTaskAsync(tx, story, chapter.Id, language, f, mood, [f.Seed.Value], [clip.Hash], planned, ct);
                }
                else if (open.TryGetValue((figureId, mood), out var next) && next.Count > 0 && !next.Any(c => planned.Contains(c.Hash)))
                    await ClipTaskAsync(tx, story, chapter.Id, language, f, mood, [.. next.Select(c => c.Seed)], [.. next.Select(c => c.Hash)], planned, ct);
            }
        }

        // speak: up to five lines of this chapter, in order
        var names = figures.Where(f => f.Number > 0).Select(f => f.Name).ToArray();
        var lines = pieces.Where(p => wanted[p.Id].Hash is { } h && have.Contains(wanted[p.Id].Clip) && !have.Contains(h) && !planned.Contains(h))
            .DistinctBy(p => wanted[p.Id].Hash).ToList();
        foreach (var group in lines.Chunk(Voices.LinesPerTask))
        {
            var input = new
            {
                language,
                names,
                lines = group.Select(p => new { id = p.Id.ToString("N"), text = p.Body, clip = wanted[p.Id].Clip, clipText = Voices.ClipText(language, wanted[p.Id].ClipMood), seed = Voices.LineSeed(p.Roll) }),
            };
            var meta = new { lines = group.ToDictionary(p => p.Id.ToString("N"), p => wanted[p.Id].Hash!) };
            await AddAsync(tx, Words.Speak, story, chapter.Id, group.Select(p => wanted[p.Id].Hash!).ToArray(), input, meta, ct);
        }

        // mix: once everything is there and the play is not this one
        if (mixHash is not null && mixHash != chapter.Play && !planned.Contains(mixHash))
        {
            var input = new { title = chapter.Title, album = head.Title, track = chapter.Number, language, items };
            await AddAsync(tx, Words.Mix, story, chapter.Id, [mixHash], input, new { ids = pieces.Select(p => p.Id.ToString("N")).ToArray() }, ct);
        }

        // where the chapter stands
        var failed = (await tx.QueryAsync("select hashes, error from worker_tasks where story_id = $1 and state = 'failed'",
                static r => (Hashes: r.GetFieldValue<string[]>(0), Error: r.IsDBNull(1) ? null : r.GetString(1)), ct, story))
            .FirstOrDefault(t => t.Hashes.Any(h => wantedSounds.Contains(h) || h == mixHash || clipNeeded(h)));
        bool clipNeeded(string h) => clips.Values.Any(c => c.Hash == h) || open.Values.Any(next => next.Any(c => c.Hash == h))
            || needed.Any(n => byId[n.Figure].Seed is null && Voices.Seeds(n.Figure, byId[n.Figure].Voice).Any(s => Voices.ClipHash(language, byId[n.Figure].Voice, Words.Calm, s) == h));

        var state = failed.Hashes is not null ? Words.Failed
            : needed.Any(n => !clips.TryGetValue(n, out var c) || !have.Contains(c.Hash)) ? Words.Voices
            : !complete ? Words.Speaking
            : mixHash != chapter.Play ? Words.Mixing
            : Words.Done;
        await tx.ExecAsync("update chapters set state = $2, error = $3 where id = $1", ct, chapter.Id, state, failed.Error);
    }

    // the seeds and hashes of the rounds of a mood clip
    private static IEnumerable<List<(int Seed, string Hash)>> MoodRounds(Figure f, int chosen, string mood, string language) => Enumerable.Range(1, Voices.MoodRounds)
        .Select(round => Voices.MoodSeeds(f.Id, f.Voice, chosen, mood, round).Select(s => (s, Voices.ClipHash(language, f.Voice, mood, s))).ToList());

    /// <summary>
    /// For each needed (figure, mood) of a figure with a voice: the clip that speaks it, with the mood of its sentence (calm when the calm clip stands in), or else the clips still to be made before
    /// one can be chosen (PIPELINE "4. Voices"). A mood whose clips are still being made is not chosen yet.
    /// </summary>
    private static async Task<(Dictionary<(Guid, string), (string Hash, string Mood)> Clips, Dictionary<(Guid, string), List<(int Seed, string Hash)>> Open)> ClipsAsync(SqlTx tx,
        List<(Guid Figure, string Mood)> needed, Dictionary<Guid, Figure> byId, string language, HashSet<string> making, CancellationToken ct)
    {
        var voiced = needed.Where(n => byId[n.Figure].Seed is not null).ToList();
        var rounds = voiced.Where(n => n.Mood != Words.Calm).ToDictionary(n => n, n => MoodRounds(byId[n.Figure], byId[n.Figure].Seed!.Value, n.Mood, language).ToList());
        string CalmHash(Figure f) => Voices.ClipHash(language, f.Voice, Words.Calm, f.Seed!.Value);

        var hashes = voiced.Select(n => CalmHash(byId[n.Figure])).Concat(rounds.Values.SelectMany(r => r).SelectMany(r => r).Select(c => c.Hash)).Distinct().ToArray();
        var made = (await tx.QueryAsync("select figure_id, hash, seed, seconds, pitch, cut, words from voice_clips where figure_id = any($1) and hash = any($2)",
                static r => (Figure: r.GetGuid(0), Hash: r.GetString(1), Clip: new ClipResult(r.GetInt32(2), r.GetDouble(3), r.GetDouble(4), r.GetBoolean(5), r.GetDouble(6))), ct,
                voiced.Select(n => n.Figure).Distinct().ToArray(), hashes))
            .ToDictionary(x => (x.Figure, x.Hash), x => x.Clip);

        var clips = new Dictionary<(Guid, string), (string Hash, string Mood)>();
        var open = new Dictionary<(Guid, string), List<(int Seed, string Hash)>>();
        foreach (var n in voiced)
        {
            var figure = byId[n.Figure];
            if (n.Mood == Words.Calm) { clips[n] = (CalmHash(figure), Words.Calm); continue; }
            var all = rounds[n].SelectMany(r => r).ToList();
            if (all.Any(c => making.Contains(c.Hash))) { open[n] = all; continue; }
            var there = all.Where(c => made.ContainsKey((n.Figure, c.Hash))).Select(c => made[(n.Figure, c.Hash)]).ToList();
            var calmPitch = made.TryGetValue((n.Figure, CalmHash(figure)), out var calm) ? calm.Pitch : 0;
            var choice = Voices.ChooseMood(there, calmPitch, Voices.ClipText(language, n.Mood), n.Mood);
            if (choice.Step == MoodStep.Clip) clips[n] = (all.First(c => c.Seed == choice.Seed).Hash, n.Mood);
            else if (choice.Step == MoodStep.Calm) clips[n] = (CalmHash(figure), Words.Calm);
            else open[n] = rounds[n].Select(r => r.Where(c => !made.ContainsKey((n.Figure, c.Hash))).ToList()).First(r => r.Count > 0);
        }
        return (clips, open);
    }

    private static async Task ClipTaskAsync(SqlTx tx, Guid story, Guid chapter, string language, Figure f, string mood, int[] seeds, string[] hashes, HashSet<string> planned, CancellationToken ct)
    {
        var input = new { language, description = f.Voice, mood, text = Voices.ClipText(language, mood), seeds };
        var meta = new { figure = f.Id, mood, hashes = seeds.Select((s, i) => (s, i)).ToDictionary(x => x.s.ToString(), x => hashes[x.i]) };
        await AddAsync(tx, Words.Clip, story, chapter, hashes, input, meta, ct);
        foreach (var h in hashes) planned.Add(h);
    }

    private static Task AddAsync(SqlTx tx, string kind, Guid story, Guid chapter, string[] hashes, object input, object meta, CancellationToken ct) =>
        tx.ExecAsync("insert into worker_tasks (id, kind, story_id, chapter_id, hashes, input, meta) values ($1, $2, $3, $4, $5, $6::jsonb, $7::jsonb)", ct,
            Ids.New(), kind, story, chapter, hashes, JsonSerializer.Serialize(input, Json), JsonSerializer.Serialize(meta, Json)).AsTask();
}
