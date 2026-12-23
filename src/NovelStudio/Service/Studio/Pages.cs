using Base.Core;
using Base.Service;
using Base.Web;
using Base.Web.Settings;

namespace NovelStudio.Studio;

public sealed record StoryHead(Guid Id, string Title, string Language);

/// <summary>The person's stories, newest first: the choice of a new chapter.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class ReadStories : Service<None, IReadOnlyList<StoryHead>>
{
    public override ServiceInfo Info => new(Op.Read, Words.ReadPermission);

    protected override async ValueTask<Result<IReadOnlyList<StoryHead>>> Run(Call<None> c) => await c.Sql.QueryAsync(
        "select id, title, language from stories where user_id = $1 order by id desc limit 200",
        static r => new StoryHead(r.GetGuid(0), r.GetString(1), r.GetString(2)), c.Ct, c.UserId);
}

/// <summary>One story of the person.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class ReadStory : Service<Guid, StoryHead>
{
    public override ServiceInfo Info => new(Op.Read, Words.ReadPermission);

    protected override async ValueTask<Result<StoryHead>> Run(Call<Guid> c)
    {
        var rows = await c.Sql.QueryAsync("select id, title, language from stories where id = $1 and user_id = $2",
            static r => new StoryHead(r.GetGuid(0), r.GetString(1), r.GetString(2)), c.Ct, c.In, c.UserId);
        return rows.Count == 1 ? rows[0] : Error.NotFound();
    }
}

/// <summary>Removes a chapter with its pieces and its audio play; the figures and voices of the story stay for the next chapter.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class DeleteChapter(IChapterAi ai) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, Words.WritePermission) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var found = await c.Tx.QueryAsync("select c.story_id, c.order_id from chapters c join stories s on s.id = c.story_id where c.id = $1 and s.user_id = $2",
            static r => (Story: r.GetGuid(0), Order: r.IsDBNull(1) ? (Guid?)null : r.GetGuid(1)), c.Ct, c.In, c.UserId);
        if (found.Count == 0) return Error.NotFound();
        await StudioStore.LockAsync(c.Tx, found[0].Story, c.Ct);
        await c.Tx.ExecAsync("delete from chapters where id = $1", c.Ct, c.In);
        // an order left running would keep the person from the next one for days
        if (found[0].Order is { } order) await ai.FinishAsync(order, c.Ct);
        return default(None);
    }
}

/// <summary>"Try again" after a failure: what failed is asked for again; a chapter whose text was never labelled starts from the beginning.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class RetryChapter(Jobs jobs) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, Words.WritePermission);

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var found = await c.Tx.QueryAsync("""
            select c.state, c.labelled, c.story_id, case when c.source is null then left(c.body, $3) else '' end, s.language from chapters c join stories s on s.id = c.story_id
            where c.id = $1 and s.user_id = $2 for update of c
            """, static r => (State: r.GetString(0), Labelled: r.GetBoolean(1), Story: r.GetGuid(2), Sample: r.GetString(3), Language: r.GetString(4)), c.Ct, c.In, c.UserId, SourceLanguage.Sample);
        if (found.Count == 0) return Error.NotFound();
        var chapter = found[0];
        if (chapter.State != Words.Failed) return default(None);
        await StudioStore.LockAsync(c.Tx, chapter.Story, c.Ct);
        await c.Tx.ExecAsync("update chapters set told = null, error = null where id = $1", c.Ct, c.In);
        if (chapter.Labelled) await Owned.ReplanAsync(c.Tx, chapter.Story, c.Ct, c.In);
        else
        {
            await c.Tx.ExecAsync("delete from pieces where chapter_id = $1", c.Ct, c.In);
            // a text that is still foreign is translated first; finished lines are kept
            var foreign = SourceLanguage.Differs(chapter.Sample, chapter.Language);
            if (foreign)
            {
                await TranslateChapter.CountLinesAsync(c.Tx, c.In, c.Ct);
                // the way it was started with stays; a chapter that was never translated takes the person's
                await c.Tx.ExecAsync($"update chapters set translate_by = coalesce(translate_by, {TranslateWay.OfPerson("$2")}) where id = $1", c.Ct, c.In, c.UserId);
            }
            await c.Tx.ExecAsync("update chapters set state = $2, ai = 'pending', ai_note = null, order_id = null, figures_done = false where id = $1", c.Ct, c.In, foreign ? Words.Translating : Words.Splitting);
            await jobs.QueueAsync(c.Tx, foreign ? TranslateJob.Name : SplitJob.Name, c.In.ToString("N"), ct: c.Ct);
        }
        return default(None);
    }
}

/// <summary>The person's setting "translate with", for the settings page.</summary>
[NoTool("a person's own settings are changed on the settings page")]
public sealed class ReadTranslateWith(SettingRules rules) : Service<None, string>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<string>> Run(Call<None> c) =>
        (await c.Sql.PersonAsync(rules, c.UserId, c.Ct)).GetValueOrDefault(Words.TranslateSetting) == $"\"{Words.ByClaude}\"" ? Words.ByClaude : Words.ByPc;
}

/// <summary>What the page of one piece needs: the piece, the figures that may say it and its chapter.</summary>
public sealed record PieceEdit(Guid Id, Guid Story, int Number, string Kind, string Text, int Figure, string Mood, bool Sure, bool HasSound, bool Labelled, IReadOnlyList<FigureName> Figures);
public sealed record FigureName(int Number, string Name);

public sealed record PieceKey(Guid Chapter, Guid Piece);

[NoTool("the studio is worked by its pages")]
public sealed class ReadPiece : Service<PieceKey, PieceEdit>
{
    public override ServiceInfo Info => new(Op.Read, Words.ReadPermission);

    protected override async ValueTask<Result<PieceEdit>> Run(Call<PieceKey> c)
    {
        // one trip for both reads; each names the owner
        var batch = c.Sql.Batch();
        var piece = batch.Add("""
            select p.id, s.id, p.number, p.kind, p.body, coalesce(f.number, 0), p.mood, p.sure, n.hash is not null, c.labelled
            from pieces p join chapters c on c.id = p.chapter_id join stories s on s.id = c.story_id
            left join figures f on f.id = p.figure_id left join sounds n on n.story_id = s.id and n.hash = p.sound
            where p.id = $1 and c.id = $2 and s.user_id = $3
            """, static r => new PieceEdit(r.GetGuid(0), r.GetGuid(1), r.GetInt32(2), r.GetString(3), r.GetString(4), r.GetInt32(5), r.GetString(6), r.GetBoolean(7), r.GetBoolean(8), r.GetBoolean(9), []), c.In.Piece, c.In.Chapter, c.UserId);
        var names = batch.Add("""
            select f.number, f.name from figures f join stories s on s.id = f.story_id join chapters c on c.story_id = s.id join pieces p on p.chapter_id = c.id
            where p.id = $1 and c.id = $2 and s.user_id = $3 order by f.number
            """, static r => new FigureName(r.GetInt32(0), r.GetString(1)), c.In.Piece, c.In.Chapter, c.UserId);
        await batch.RunAsync(c.Ct);
        var (found, figures) = (piece.Items, names.Items);
        if (found.Count == 0) return Error.NotFound();
        return found[0] with { Figures = figures };
    }
}
