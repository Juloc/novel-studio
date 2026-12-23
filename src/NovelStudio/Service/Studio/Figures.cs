using Base.Core;
using Base.Service;

namespace NovelStudio.Studio;

/// <summary>The words a figure is described with, and the check of a name (the same for a new and a changed figure).</summary>
public static class FigureWords
{
    public static readonly string[] Sexes = ["male", "female", "unknown"];
    public static readonly string[] Ages = ["child", "teen", "adult", "old", "unknown"];
    public const int LongestName = 80;

    internal static (string Name, Validator Check) Clean(string name, string sex, string age)
    {
        var v = new Validator();
        var clean = v.Text("name", name, LongestName);
        v.OneOf("sex", sex, Sexes);
        v.OneOf("age", age, Ages);
        return (clean, v);
    }

    internal static readonly Error Taken = Error.Conflict("figure.exists", "A figure with this name is there already.");
}

/// <param name="Chapter">Added from a chapter's page: the figure is listed there as new.</param>
public sealed record NewFigure(Guid Story, string Name, string Sex, string Age, Guid? Chapter = null);

/// <summary>A figure by hand, without the AI: the narrator of a chapter can then be replaced piece by piece.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class AddFigure : Service<NewFigure, Guid>
{
    public override ServiceInfo Info => new(Op.Write, Words.WritePermission);

    protected override Error? Validate(NewFigure input) => FigureWords.Clean(input.Name, input.Sex, input.Age).Check.Error;

    protected override async ValueTask<Result<Guid>> Run(Call<NewFigure> c)
    {
        var name = FigureWords.Clean(c.In.Name, c.In.Sex, c.In.Age).Name;
        var found = await c.Tx.QueryAsync("select language from stories where id = $1 and user_id = $2 for update", static r => r.GetString(0), c.Ct, c.In.Story, c.UserId);
        if (found.Count == 0) return Error.NotFound();
        var figures = await StudioStore.FiguresAsync(c.Tx, c.In.Story, c.Ct);
        if (figures.Any(f => f.Aliases.Prepend(f.Name).Contains(name, StringComparer.OrdinalIgnoreCase))) return FigureWords.Taken;
        if (c.In.Chapter is { } at && (await c.Tx.QueryAsync("select 1 from chapters where id = $1 and story_id = $2", static r => 1, c.Ct, at, c.In.Story)).Count == 0) return Error.NotFound();
        var id = Ids.New();
        await c.Tx.ExecAsync("insert into figures (id, story_id, number, name, sex, age, voice, by_hand) values ($1, $2, $3, $4, $5, $6, $7, true)", c.Ct,
            id, c.In.Story, figures.Max(f => f.Number) + 1, name, c.In.Sex, c.In.Age, Voices.Describe(c.In.Sex, c.In.Age, "", found[0]));
        await c.Tx.ExecAsync("delete from removed_names where story_id = $1 and lower(name) = lower($2)", c.Ct, c.In.Story, name);
        if (c.In.Chapter is { } chapter)
        {
            await c.Tx.ExecAsync("insert into chapter_figures (chapter_id, figure_id, fresh) values ($1, $2, true)", c.Ct, chapter, id);
            await ChapterFigureStore.RecountAsync(c.Tx, id, c.Ct);
        }
        return id;
    }
}

public sealed record FigureChange(Guid Figure, string Name, string Sex, string Age);

/// <summary>Rename a figure (the old name stays known) or change its sex and age, which makes a new voice and everything it says.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class UpdateFigure : Service<FigureChange, None>
{
    public override ServiceInfo Info => new(Op.Write, Words.WritePermission);

    protected override Error? Validate(FigureChange input) => FigureWords.Clean(input.Name, input.Sex, input.Age).Check.Error;

    protected override async ValueTask<Result<None>> Run(Call<FigureChange> c)
    {
        var name = FigureWords.Clean(c.In.Name, c.In.Sex, c.In.Age).Name;
        var found = await c.Tx.QueryAsync("select s.id, s.language from figures f join stories s on s.id = f.story_id where f.id = $1 and s.user_id = $2",
            static r => (Story: r.GetGuid(0), Language: r.GetString(1)), c.Ct, c.In.Figure, c.UserId);
        if (found.Count == 0) return Error.NotFound();
        var (story, language) = found[0];
        await StudioStore.LockAsync(c.Tx, story, c.Ct);
        var figures = await StudioStore.FiguresAsync(c.Tx, story, c.Ct);
        var figure = figures.First(f => f.Id == c.In.Figure);
        if (figure.Number == 0) return Error.Invalid("invalid", "The narrator has no name to change.");
        if (figures.Any(f => f.Id != figure.Id && f.Aliases.Prepend(f.Name).Contains(name, StringComparer.OrdinalIgnoreCase))) return FigureWords.Taken;
        var aliases = figure.Name == name ? figure.Aliases : [.. figure.Aliases.Append(figure.Name).Where(a => !a.Equals(name, StringComparison.OrdinalIgnoreCase)).Distinct()];
        await c.Tx.ExecAsync("update figures set name = $2, aliases = $3 where id = $1", c.Ct, figure.Id, name, aliases);
        if (figure.Name != name)
        {
            await c.Tx.ExecAsync("delete from removed_names where story_id = $1 and lower(name) = lower($2)", c.Ct, story, name);
            await ChapterFigureStore.RecountAsync(c.Tx, figure.Id, c.Ct);
        }
        if (c.In.Sex != figure.Sex || c.In.Age != figure.Age)
        {
            await c.Tx.ExecAsync("update figures set sex = $2, age = $3, voice = $4, seed = null where id = $1", c.Ct, figure.Id, c.In.Sex, c.In.Age, Voices.Describe(c.In.Sex, c.In.Age, "", language));
            await Owned.ReplanAsync(c.Tx, story, c.Ct);
        }
        return default(None);
    }
}
