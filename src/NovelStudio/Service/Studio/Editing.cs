using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web;

namespace NovelStudio.Studio;

/// <summary>Finds what a person may change and refuses the rest: a piece, a figure or a chapter of another person is not there.</summary>
internal static class Owned
{
    public static readonly Error Busy = Error.Conflict("chapter.busy", "The chapter is still being worked on.");

    public static async Task<(Guid Story, Guid Chapter, bool Labelled)?> PieceAsync(SqlTx tx, Guid user, Guid piece, CancellationToken ct)
    {
        var rows = await tx.QueryAsync("""
            select s.id, c.id, c.labelled from pieces p join chapters c on c.id = p.chapter_id join stories s on s.id = c.story_id where p.id = $1 and s.user_id = $2
            """, static r => (r.GetGuid(0), r.GetGuid(1), r.GetBoolean(2)), ct, piece, user);
        return rows.Count == 1 ? rows[0] : null;
    }

    /// <summary>A change asks for another try of what failed in this story.</summary>
    public static async Task ReplanAsync(SqlTx tx, Guid story, CancellationToken ct, Guid? chapter = null)
    {
        await tx.ExecAsync("delete from worker_tasks where story_id = $1 and state = 'failed'", ct, story);
        await Planner.AdvanceAsync(tx, story, ct, chapter);
    }
}

/// <summary>What a person changes about a piece; a value that is null stays.</summary>
/// <param name="Figure">The number of the figure in the story.</param>
public sealed record PieceChange(Guid Piece, int? Figure = null, string? Mood = null, string? Text = null);

/// <summary>Speaker, mood and spoken text of a piece, set by a person: the AI never changes such a piece again; only this sound (a clip for a new mood) and the mix are made again.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class SetPiece : Service<PieceChange, None>
{
    public const int LongestPiece = 1000;

    public override ServiceInfo Info => new(Op.Write, Words.WritePermission);

    protected override Error? Validate(PieceChange input)
    {
        var v = new Validator();
        if (input.Mood is not null) v.OneOf("mood", input.Mood, Words.Moods);
        if (input.Text is not null) v.Text("text", input.Text, LongestPiece);
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<PieceChange> c)
    {
        if (await Owned.PieceAsync(c.Tx, c.UserId, c.In.Piece, c.Ct) is not { } piece) return Error.NotFound();
        if (!piece.Labelled) return Owned.Busy;
        await StudioStore.LockAsync(c.Tx, piece.Story, c.Ct);
        Guid? figure = null;
        if (c.In.Figure is { } number)
        {
            var found = await c.Tx.QueryAsync("select id from figures where story_id = $1 and number = $2", static r => r.GetGuid(0), c.Ct, piece.Story, number);
            if (found.Count == 0) return Error.Invalid("invalid", "There is no such figure.");
            figure = found[0];
        }
        await c.Tx.ExecAsync("update pieces set figure_id = coalesce($2, figure_id), mood = coalesce($3, mood), body = coalesce($4, body), sure = true, by_person = true where id = $1", c.Ct,
            c.In.Piece, figure, c.In.Mood, c.In.Text?.Trim());
        await Owned.ReplanAsync(c.Tx, piece.Story, c.Ct, piece.Chapter);
        return default(None);
    }
}

/// <summary>"Again": the sound of a piece with the next roll, then the mix.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class SpeakAgain : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, Words.WritePermission);

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        if (await Owned.PieceAsync(c.Tx, c.UserId, c.In, c.Ct) is not { } piece) return Error.NotFound();
        if (!piece.Labelled) return Owned.Busy;
        await StudioStore.LockAsync(c.Tx, piece.Story, c.Ct);
        await c.Tx.ExecAsync("update pieces set roll = roll + 1 where id = $1", c.Ct, c.In);
        await Owned.ReplanAsync(c.Tx, piece.Story, c.Ct, piece.Chapter);
        return default(None);
    }
}

/// <summary>Starts the AI again for a chapter (after it was off, or to ask anew). What a person set stays.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class RestartAi(Jobs jobs, IChapterAi ai) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, Words.WritePermission);

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var found = await c.Tx.QueryAsync("""
            select c.labelled, length(c.body), (select count(*)::int from pieces p where p.chapter_id = c.id and p.kind <> 'narration'), c.story_id
            from chapters c join stories s on s.id = c.story_id where c.id = $1 and s.user_id = $2 for update of c
            """, static r => (Labelled: r.GetBoolean(0), Chars: r.GetInt32(1), Spoken: r.GetInt32(2), Story: r.GetGuid(3)), c.Ct, c.In, c.UserId);
        if (found.Count == 0) return Error.NotFound();
        var chapter = found[0];
        if (!chapter.Labelled) return Owned.Busy;
        var order = await ai.StartAsync(c.Tx, c.UserId, 2 + 3 * SplitJob.Batches(chapter.Spoken) + SplitJob.Batches(chapter.Chars, SplitJob.CharsPerFiguresCall) - 1, c.Ct);
        if (!order.Ok) return order.Error!;
        await c.Tx.ExecAsync("update chapters set ai = 'pending', ai_note = null, order_id = $2, figures_done = false, labelled = false, state = 'figures', error = null, may_wait = true, told = null where id = $1", c.Ct, c.In, order.Value);
        await c.Tx.ExecAsync("update chapter_figures set fresh = false where chapter_id = $1", c.Ct, c.In);
        await c.Tx.ExecAsync("update pieces set ai_done = false, looked = false, rule_figure = null where chapter_id = $1 and not by_person", c.Ct, c.In);
        await c.Tx.ExecAsync("delete from worker_tasks where story_id = $1 and state = 'failed'", c.Ct, chapter.Story);
        await jobs.QueueAsync(c.Tx, FiguresJob.Name, c.In.ToString("N"), ct: c.Ct);
        return default(None);
    }
}

/// <summary>
/// For a chapter that was split from a text in another language than its story's: what was made from it is thrown away (pieces, tasks, the audio play, figures no other chapter uses) and it starts
/// again with the translation.
/// </summary>
[NoTool("the studio is worked by its pages")]
public sealed class TranslateChapter(Jobs jobs, IChapterAi ai) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, Words.WritePermission);

    /// <summary>How many lines there are to translate, for the progress.</summary>
    internal static async Task CountLinesAsync(SqlTx tx, Guid chapter, CancellationToken ct)
    {
        var body = (await tx.QueryAsync("select body from chapters where id = $1", static r => r.GetString(0), ct, chapter))[0];
        await tx.ExecAsync("update chapters set source_lines = $2 where id = $1", ct, chapter, TranslateJob.Lines(body).Count);
    }

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var found = await c.Tx.QueryAsync("""
            select c.state, c.labelled, c.story_id, c.order_id, c.source is null, left(c.body, $3), s.language, c.number, c.title, s.title
            from chapters c join stories s on s.id = c.story_id where c.id = $1 and s.user_id = $2 for update of c
            """, static r => (State: r.GetString(0), Labelled: r.GetBoolean(1), Story: r.GetGuid(2), Order: r.IsDBNull(3) ? (Guid?)null : r.GetGuid(3), Original: r.GetBoolean(4), Sample: r.GetString(5),
                Language: r.GetString(6), Number: r.GetInt32(7), Title: r.GetString(8), StoryTitle: r.GetString(9)), c.Ct, c.In, c.UserId, SourceLanguage.Sample);
        if (found.Count == 0) return Error.NotFound();
        var chapter = found[0];
        if (!chapter.Original || !SourceLanguage.Differs(chapter.Sample, chapter.Language)) return default(None);
        if (!chapter.Labelled && chapter.State != Words.Failed) return Owned.Busy;          // a job is working on it
        await StudioStore.LockAsync(c.Tx, chapter.Story, c.Ct);
        await ThrowAwayAsync(c.Tx, ai, c.In, chapter.Story, chapter.Order, c.Ct);
        // a title that is the heading of the text came from it; another one was typed by the person and stays
        var heading = CreateChapter.HeadingOf(chapter.Sample);
        await c.Tx.ExecAsync($"update chapters set title_from_text = $2, story_from_text = $3, translate_by = {TranslateWay.OfPerson("$4")} where id = $1", c.Ct,
            c.In, chapter.Title == heading, chapter.StoryTitle == heading, c.UserId);
        await StartAsync(c.Tx, jobs, c.In, chapter.Story, c.Ct);
        return default(None);
    }

    // what was made from the chapter's text goes: pieces, tasks, the audio play, and figures no other chapter uses
    internal static async Task ThrowAwayAsync(SqlTx tx, IChapterAi ai, Guid chapter, Guid story, Guid? order, CancellationToken ct)
    {
        if (order is { } running) await ai.FinishAsync(running, ct);
        await tx.ExecAsync("delete from worker_tasks where chapter_id = $1", ct, chapter);
        await tx.ExecAsync("delete from plays where chapter_id = $1", ct, chapter);
        await tx.ExecAsync("delete from pieces where chapter_id = $1", ct, chapter);
        await tx.ExecAsync("delete from chapter_figures where chapter_id = $1", ct, chapter);
        await tx.ExecAsync("""
            delete from figures f where f.story_id = $1 and f.number > 0 and not exists (select 1 from pieces p where p.figure_id = f.id)
              and not exists (select 1 from chapters o where o.story_id = $1 and o.id <> $2 and o.figures_done and not o.labelled)
            """, ct, story, chapter);
    }

    // the chapter's text, the original again, starts with the translation
    internal static async Task StartAsync(SqlTx tx, Jobs jobs, Guid chapter, Guid story, CancellationToken ct)
    {
        await tx.ExecAsync("""
            update chapters set state = 'translating', ai = 'pending', ai_note = null, order_id = null, figures_done = false, labelled = false, error = null, told = null, translated = '{}', may_wait = true, figures_listed = false
              where id = $1
            """, ct, chapter);
        await CountLinesAsync(tx, chapter, ct);
        // the other chapters of the story may have shared a task for a voice with this one
        await Owned.ReplanAsync(tx, story, ct);
        await jobs.QueueAsync(tx, TranslateJob.Name, chapter.ToString("N"), ct: ct);
    }
}

/// <summary>Who translates, as SQL: the person's setting, the PC when nothing is stored.</summary>
internal static class TranslateWay
{
    /// <param name="user">The parameter that holds the person.</param>
    public static string OfPerson(string user) =>
        $"""coalesce((select case when u.value = '"{Words.ByClaude}"'::jsonb then '{Words.ByClaude}' else '{Words.ByPc}' end from user_settings u where u.user_id = {user} and u.key = '{Words.TranslateSetting}'), '{Words.ByPc}')""";
}

/// <summary>
/// "Translate with Claude" for a chapter the PC translates or translated: what was made from the translation is thrown away and the AI translates the original anew. 404 for another person's chapter.
/// </summary>
[NoTool("the studio is worked by its pages")]
public sealed class TranslateWithClaude(Jobs jobs, IChapterAi ai) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, Words.WritePermission);

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var found = await c.Tx.QueryAsync("""
            select c.state, c.story_id, c.order_id, c.source is not null, c.translate_by, c.error
            from chapters c join stories s on s.id = c.story_id where c.id = $1 and s.user_id = $2 for update of c
            """, static r => (State: r.GetString(0), Story: r.GetGuid(1), Order: r.IsDBNull(2) ? (Guid?)null : r.GetGuid(2), Translated: r.GetBoolean(3), By: r.IsDBNull(4) ? null : r.GetString(4),
                Error: r.IsDBNull(5) ? null : r.GetString(5)), c.Ct, c.In, c.UserId);
        if (found.Count == 0) return Error.NotFound();
        var chapter = found[0];
        if (chapter.By != Words.ByPc || !(chapter.Translated || chapter.State == Words.Translating || (chapter.State == Words.Failed && chapter.Error == TranslateJob.Failure))) return default(None);
        if (chapter.State is Words.Splitting or Words.Figures or Words.Labelling) return Owned.Busy;          // a job is working on it
        await StudioStore.LockAsync(c.Tx, chapter.Story, c.Ct);
        await TranslateChapter.ThrowAwayAsync(c.Tx, ai, c.In, chapter.Story, chapter.Order, c.Ct);
        await c.Tx.ExecAsync("update chapters set body = coalesce(source, body), source = null, translate_by = $2 where id = $1", c.Ct, c.In, Words.ByClaude);
        await TranslateChapter.StartAsync(c.Tx, jobs, c.In, chapter.Story, c.Ct);
        return default(None);
    }
}

/// <param name="Seeds">The calm clips of the description as it is now, to choose from.</param>
public sealed record ClipView(int Seed, double Seconds, double Pitch, bool Cut, double Words);
public sealed record FigureView(Guid Id, int Number, string Name, string[] Aliases, string Sex, string Age, string Role, string Voice, int? Seed, IReadOnlyList<ClipView> Seeds);

/// <summary>The figures of a story with their voices and the clips to choose from.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class ReadFigures : Service<Guid, IReadOnlyList<FigureView>>
{
    public override ServiceInfo Info => new(Op.Read, Words.ReadPermission);

    protected override async ValueTask<Result<IReadOnlyList<FigureView>>> Run(Call<Guid> c)
    {
        // one trip for the three reads; each names the owner
        var batch = c.Sql.Batch();
        var language = batch.Add("select language from stories where id = $1 and user_id = $2", static r => r.GetString(0), c.In, c.UserId);
        var all = batch.Add("select f.id, f.number, f.name, f.aliases, f.sex, f.age, f.role, f.voice, f.seed from figures f join stories s on s.id = f.story_id where s.id = $1 and s.user_id = $2 order by f.number", StudioStore.ReadFigure, c.In, c.UserId);
        var made = batch.Add("""
            select v.figure_id, v.hash, v.seed, v.seconds, v.pitch, v.cut, v.words from voice_clips v join figures f on f.id = v.figure_id join stories s on s.id = f.story_id
            where s.id = $1 and s.user_id = $2 and v.mood = 'calm' order by v.seed
            """, static r => (Figure: r.GetGuid(0), Hash: r.GetString(1), Clip: new ClipView(r.GetInt32(2), r.GetDouble(3), r.GetDouble(4), r.GetBoolean(5), r.GetDouble(6))), c.In, c.UserId);
        await batch.RunAsync(c.Ct);
        var (story, figures, clips) = (language.Items, all.Items, made.Items);
        if (story.Count == 0) return Error.NotFound();
        return figures.Select(f => new FigureView(f.Id, f.Number, f.Name, f.Aliases, f.Sex, f.Age, f.Role, f.Voice, f.Seed,
            [.. clips.Where(x => x.Figure == f.Id && x.Hash == Voices.ClipHash(story[0], f.Voice, Words.Calm, x.Clip.Seed)).Select(x => x.Clip)])).ToList();
    }
}

public sealed record ClipChoice(Guid Figure, int Seed);

/// <summary>Another of the clips becomes the voice: its clips and sounds and the mixes are made again.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class ChooseClip : Service<ClipChoice, None>
{
    public override ServiceInfo Info => new(Op.Write, Words.WritePermission);

    protected override async ValueTask<Result<None>> Run(Call<ClipChoice> c)
    {
        var found = await c.Tx.QueryAsync("""
            select s.id, s.language, f.voice from figures f join stories s on s.id = f.story_id where f.id = $1 and s.user_id = $2
            """, static r => (Story: r.GetGuid(0), Language: r.GetString(1), Voice: r.GetString(2)), c.Ct, c.In.Figure, c.UserId);
        if (found.Count == 0) return Error.NotFound();
        var (story, language, voice) = found[0];
        await StudioStore.LockAsync(c.Tx, story, c.Ct);
        var hash = Voices.ClipHash(language, voice, Words.Calm, c.In.Seed);
        if ((await c.Tx.QueryAsync("select 1 from voice_clips where figure_id = $1 and hash = $2", static r => 1, c.Ct, c.In.Figure, hash)).Count == 0)
            return Error.Invalid("invalid", "There is no such clip.");
        await c.Tx.ExecAsync("update figures set seed = $2 where id = $1", c.Ct, c.In.Figure, c.In.Seed);
        await Owned.ReplanAsync(c.Tx, story, c.Ct);
        return default(None);
    }
}

public sealed record VoiceChange(Guid Figure, string Description);

/// <summary>A new description of a voice: new calm clips in four seeds, one is chosen by itself, and what the figure says is made again.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class SetVoice : Service<VoiceChange, None>
{
    public const int LongestDescription = 600;

    public override ServiceInfo Info => new(Op.Write, Words.WritePermission);

    protected override Error? Validate(VoiceChange input)
    {
        var v = new Validator();
        v.Text("description", input.Description, LongestDescription);
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<VoiceChange> c)
    {
        var found = await c.Tx.QueryAsync("select s.id from figures f join stories s on s.id = f.story_id where f.id = $1 and s.user_id = $2", static r => r.GetGuid(0), c.Ct, c.In.Figure, c.UserId);
        if (found.Count == 0) return Error.NotFound();
        await StudioStore.LockAsync(c.Tx, found[0], c.Ct);
        await c.Tx.ExecAsync("update figures set voice = $2, seed = null where id = $1", c.Ct, c.In.Figure, c.In.Description.Trim());
        await Owned.ReplanAsync(c.Tx, found[0], c.Ct);
        return default(None);
    }
}
