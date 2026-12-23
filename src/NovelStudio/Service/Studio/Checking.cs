using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web;

namespace NovelStudio.Studio;

/// <summary>"Passt, weiter": a chapter that waits for the person at its new figures goes on to the speakers. A chapter that does not wait stays as it is.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class ConfirmFigures(Jobs jobs) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, Words.WritePermission);

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var found = await c.Tx.QueryAsync("select c.state from chapters c join stories s on s.id = c.story_id where c.id = $1 and s.user_id = $2 for update of c",
            static r => r.GetString(0), c.Ct, c.In, c.UserId);
        if (found.Count == 0) return Error.NotFound();
        if (found[0] != Words.Checking) return default(None);
        await c.Tx.ExecAsync("update chapters set state = 'labelling' where id = $1", c.Ct, c.In);
        await jobs.QueueAsync(c.Tx, LabelJob.Name, c.In.ToString("N"), ct: c.Ct);
        return default(None);
    }
}

/// <summary>What merging and removing share: whose figure it is, the narrator is never touched, and nothing while a job of the story works on the figures.</summary>
internal static class FigureChanges
{
    /// <summary>The story of the figure with the story locked, and all its figures; the error otherwise.</summary>
    public static async Task<Result<(Guid Story, List<Figure> Figures, Figure Figure)>> OpenAsync(SqlTx tx, Guid user, Guid figure, CancellationToken ct)
    {
        var found = await tx.QueryAsync("select f.story_id from figures f join stories s on s.id = f.story_id where f.id = $1 and s.user_id = $2", static r => r.GetGuid(0), ct, figure, user);
        if (found.Count == 0) return Error.NotFound();
        var story = found[0];
        await StudioStore.LockAsync(tx, story, ct);
        var figures = await StudioStore.FiguresAsync(tx, story, ct);
        var one = figures.FirstOrDefault(f => f.Id == figure);
        if (one is null) return Error.NotFound();
        if (one.Number == 0) return Error.Invalid("invalid", "The narrator stays.");
        // the jobs hold the figures in memory while they read and label: what they write would name a figure that is gone
        if ((await tx.QueryAsync("select 1 from chapters where story_id = $1 and not labelled and state in ('figures', 'labelling') limit 1", static r => 1, ct, story)).Count > 0) return Owned.Busy;
        return (story, figures, one);
    }
}

public sealed record FigureMerge(Guid Figure, Guid Into);

/// <summary>Two figures are one: the other keeps its voice, takes the names as other names and everything the merged one says.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class MergeFigure : Service<FigureMerge, None>
{
    public override ServiceInfo Info => new(Op.Write, Words.WritePermission);

    protected override async ValueTask<Result<None>> Run(Call<FigureMerge> c)
    {
        var opened = await FigureChanges.OpenAsync(c.Tx, c.UserId, c.In.Figure, c.Ct);
        if (!opened.Ok) return opened.Error!;
        var (story, figures, gone) = opened.Value;
        var kept = figures.FirstOrDefault(f => f.Id == c.In.Into);
        if (kept is null) return Error.NotFound();
        if (kept.Number == 0 || kept.Id == gone.Id) return Error.Invalid("invalid", "There is nothing to merge into.");

        var aliases = kept.Aliases.Concat(gone.Aliases.Prepend(gone.Name)).Where(a => !a.Equals(kept.Name, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        await c.Tx.ExecAsync("update figures set aliases = $2 where id = $1", c.Ct, kept.Id, aliases);
        await c.Tx.ExecAsync("update pieces p set figure_id = $3 from chapters x where x.id = p.chapter_id and x.story_id = $1 and p.figure_id = $2", c.Ct, story, gone.Id, kept.Id);
        await c.Tx.ExecAsync("update pieces p set rule_figure = $3 from chapters x where x.id = p.chapter_id and x.story_id = $1 and p.rule_figure = $2", c.Ct, story, gone.Id, kept.Id);
        // a chapter that had only the merged one now has the kept one, which is not new to the story
        await c.Tx.ExecAsync("insert into chapter_figures (chapter_id, figure_id) select chapter_id, $2 from chapter_figures where figure_id = $1 on conflict do nothing", c.Ct, gone.Id, kept.Id);
        await c.Tx.ExecAsync("delete from figures where id = $1", c.Ct, gone.Id);
        await ChapterFigureStore.RecountAsync(c.Tx, kept.Id, c.Ct);
        await Owned.ReplanAsync(c.Tx, story, c.Ct);
        return default(None);
    }
}

/// <summary>"That is no figure": what it says goes to the narrator, not sure, and its names are remembered so that the AI does not bring it back.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class RemoveFigure : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, Words.WritePermission) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var opened = await FigureChanges.OpenAsync(c.Tx, c.UserId, c.In, c.Ct);
        if (!opened.Ok) return opened.Error!;
        var (story, figures, gone) = opened.Value;
        var narrator = figures.First(f => f.Number == 0);
        await c.Tx.ExecAsync("insert into removed_names (story_id, name) select $1, unnest($2::text[]) on conflict do nothing", c.Ct, story, gone.Aliases.Prepend(gone.Name).ToArray());
        await c.Tx.ExecAsync("update pieces p set figure_id = $3, sure = false, by_person = false from chapters x where x.id = p.chapter_id and x.story_id = $1 and p.figure_id = $2", c.Ct, story, gone.Id, narrator.Id);
        await c.Tx.ExecAsync("update pieces p set rule_figure = null from chapters x where x.id = p.chapter_id and x.story_id = $1 and p.rule_figure = $2", c.Ct, story, gone.Id);
        await c.Tx.ExecAsync("delete from figures where id = $1", c.Ct, gone.Id);
        await Owned.ReplanAsync(c.Tx, story, c.Ct);
        return default(None);
    }
}
