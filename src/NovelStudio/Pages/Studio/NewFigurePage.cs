using Base.Core;
using Base.Ui;

namespace NovelStudio.Studio;

/// <summary>A figure by hand.</summary>
[Page("/stories/{id:guid}/figures/new", Words.WritePermission, MaxBody = 8192)]
public sealed class NewFigurePage(ReadStory readStory, AddFigure add) : Page
{
    private StoryHead _story = null!;

    public override async ValueTask Load(PageContext c)
    {
        var story = await c.Run(readStory, c.RouteGuid("id") ?? Guid.Empty);
        if (!story.Ok) { c.Fail(story.Error!); return; }
        _story = story.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await Load(c);
        if (c.Error is not null) return PageResult.Fail(c.Error);
        var result = await c.Run(add, new NewFigure(_story.Id, form.Get("name"), form.Get("sex"), form.Get("age")));
        return result.Ok ? PageResult.Redirect("/stories/" + _story.Id + "/voices", "hint.figure_added") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var back = "/stories/" + _story.Id + "/voices";
        page.Title("figures.add").AddDialog(new FormDialog<object?>("figures.add", back.Replace("/voices", "/figures/new"), back, null, _ => FigureForm.Fields(Form, "", "unknown", "unknown")) { SubmitKey = "figures.add_button" });
    }
}

/// <summary>The fields of a figure, shared by the page of a new one and of an existing one.</summary>
internal static class FigureForm
{
    public static IComponent[] Fields(FormState state, string name, string sex, string age) =>
    [
        new FormControl("name", "figures.name", state, maxLength: FigureWords.LongestName, start: name).Required().Hints("off"),
        new FormSelect("sex", "figures.sex", state, [.. FigureWords.Sexes.Select(v => new Choice(v, "sex." + v))], sex),
        new FormSelect("age", "figures.age", state, [.. FigureWords.Ages.Select(v => new Choice(v, "age." + v))], age),
    ];
}
