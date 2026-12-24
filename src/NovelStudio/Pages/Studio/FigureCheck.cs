using Base.Core;
using Base.Ui;

namespace NovelStudio.Studio;

/// <summary>The figures of a chapter on its page: each with what is known and how often the text names it, a way to correct them, the switch and, while the chapter waits, "go on".</summary>
internal static class FigureCheck
{
    public static IComponent Of(ChapterView chapter, bool canWrite, FormState form)
    {
        var here = "/chapters/" + chapter.Id;
        var rows = chapter.Figures.Select(IComponent (f) =>
        {
            IComponent name = f.Fresh ? new Group(new Text(f.Name), new Text(" "), Badge.Info("figures.new")) : new Text(f.Name);
            var sub = new Written((ref Html h, object? _) =>
            {
                h.T("sex." + f.Sex);
                h.Text(" · ");
                h.T("age." + f.Age);
                if (f.Role.Length > 0) { h.Text(" · "); h.Text(f.Role); }
                else if (f.ByHand) { h.Text(" · "); h.T("figures.by_hand"); }
                h.Text(" · ");
                if (f.Mentions == 0) h.T("figures.unnamed");
                else h.Plural("figures.mentions", f.Mentions);
            });
            // on a phone the base makes it its round icon key beside the name; the word stays for a screen reader
            IComponent[] end = canWrite ? [new LinkButton(here + "/figures/" + f.Id, "figures.change", ButtonKind.Tonal) { IconName = Ic.Edit, Dialog = true, PhoneRound = true }] : [];
            return new ListRow(new Lead(Ic.User), name, sub, end) { Id = "figure-" + f.Id.ToString("N") };
        }).ToList();

        var card = new List<IComponent>();
        card.Add(rows.Count > 0 ? new RowList(rows) : Notice.Info("figures.none"));
        if (canWrite) card.Add(new El(Tag.Div, new LinkButton(here + "/figures/new", "figures.missing", ButtonKind.Quiet) { IconName = Ic.Plus, Dialog = true }).Class("cluster"));
        var fresh = chapter.Figures.Count(f => f.Fresh);
        var parts = new List<IComponent>
        {
            new Card("figures.here", [.. card]) { Id = "figures", Action = fresh > 0 ? new Muted(new Say("figures.new_count", ("n", fresh.ToString(System.Globalization.CultureInfo.InvariantCulture)))) : null },
        };
        if (canWrite)
        {
            parts.Add(new Card(null, new Form(here, new HiddenField("do", "wait"), new FormSwitch("wait", "figures.wait", form, chapter.Waits, "figures.wait_hint")) { Id = "wait-form", Autosave = true }));
            if (chapter.State == Words.Checking)
                parts.Add(new El(Tag.Div, new PostButton(here, "figures.go") { Kind = ButtonKind.Primary, Mini = false, IconName = Ic.Check, Fields = [("do", "confirm")] }).Class("cluster"));
        }
        return new El(Tag.Div, [.. parts]).Class("stack");
    }
}

/// <summary>What the dialogs of a chapter's figures read: the chapter (which is the person's) and the figures of its story.</summary>
public abstract class ChapterFigureDialog(ReadChapter readChapter) : Page
{
    private protected ChapterView Chapter = null!;

    private protected string Here => "/chapters/" + Chapter.Id;

    private protected async ValueTask<bool> ChapterAsync(PageContext c)
    {
        var chapter = await c.Run(readChapter, c.RouteGuid("id") ?? Guid.Empty);
        if (!chapter.Ok) { c.Fail(chapter.Error!); return false; }
        Chapter = chapter.Value;
        return true;
    }
}

/// <summary>"Figure missing": one more figure for the story, listed in this chapter.</summary>
[Page("/chapters/{id:guid}/figures/new", Words.WritePermission, MaxBody = 8192)]
public sealed class ChapterNewFigurePage(ReadChapter readChapter, AddFigure add) : ChapterFigureDialog(readChapter)
{
    public override async ValueTask Load(PageContext c) => await ChapterAsync(c);

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!await ChapterAsync(c)) return PageResult.Fail(c.Error!);
        var result = await c.Run(add, new NewFigure(Chapter.Story, form.Get("name"), form.Get("sex"), form.Get("age"), Chapter.Id));
        return result.Ok ? PageResult.Redirect(Here, "hint.figure_added") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("figures.missing").AddDialog(new FormDialog<object?>("figures.missing", Here + "/figures/new", Here, null, _ => FigureForm.Fields(Form, "", "unknown", "unknown")) { SubmitKey = "figures.add_button", Over = false });
}

/// <summary>"Change": name, sex and age, "is the same figure as" and "is no figure".</summary>
[Page("/chapters/{id:guid}/figures/{figure:guid}", Words.WritePermission, MaxBody = 8192)]
public sealed class ChapterFigurePage(ReadChapter readChapter, ReadFigures readFigures, UpdateFigure update, MergeFigure merge) : ChapterFigureDialog(readChapter)
{
    private FigureView _figure = null!;
    private IReadOnlyList<FigureView> _others = [];

    public override async ValueTask Load(PageContext c)
    {
        if (!await ChapterAsync(c)) return;
        var figures = await c.Run(readFigures, Chapter.Story);
        if (!figures.Ok) { c.Fail(figures.Error!); return; }
        var figure = figures.Value.FirstOrDefault(f => f.Id == c.RouteGuid("figure") && f.Number > 0);
        if (figure is null) { c.Fail(Error.NotFound()); return; }
        _figure = figure;
        _others = [.. figures.Value.Where(f => f.Number > 0 && f.Id != figure.Id)];
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await Load(c);
        if (c.Error is not null) return PageResult.Fail(c.Error);
        if (Guid.TryParse(form.Get("same"), out var into))
        {
            var merged = await c.Run(merge, new FigureMerge(_figure.Id, into));
            return merged.Ok ? PageResult.Redirect(Here, "hint.figure_merged") : PageResult.From(merged.Error!);
        }
        var updated = await c.Run(update, new FigureChange(_figure.Id, form.Get("name"), form.Get("sex"), form.Get("age")));
        return updated.Ok ? PageResult.Redirect(Here, "hint.figure_saved") : PageResult.From(updated.Error!);
    }

    public override void Define(PageBody page)
    {
        var here = Here + "/figures/" + _figure.Id;
        Choice[] same = [new("", "figures.same_none"), .. _others.Select(f => new Choice(f.Id.ToString(), "figures.same_none", Text: f.Name))];
        page.TitleOf(_figure.Name).AddDialog(new FormDialog<object?>("figures.change_title", here, Here, null,
            _ => [.. FigureForm.Fields(Form, _figure.Name, _figure.Sex, _figure.Age), new FormSelect("same", "figures.same", Form, same, "")])
        {
            Start = [new LinkButton(here + "/remove", "figures.not_one", ButtonKind.QuietDanger) { IconName = Ic.Trash, Dialog = true }],
        });
    }
}

/// <summary>The question before a figure is taken out of the story.</summary>
[Page("/chapters/{id:guid}/figures/{figure:guid}/remove", Words.WritePermission)]
public sealed class RemoveFigurePage(ReadChapter readChapter, ReadFigures readFigures, RemoveFigure remove) : ChapterFigureDialog(readChapter)
{
    private FigureView _figure = null!;

    public override async ValueTask Load(PageContext c)
    {
        if (!await ChapterAsync(c)) return;
        var figures = await c.Run(readFigures, Chapter.Story);
        if (!figures.Ok) { c.Fail(figures.Error!); return; }
        var figure = figures.Value.FirstOrDefault(f => f.Id == c.RouteGuid("figure") && f.Number > 0);
        if (figure is null) { c.Fail(Error.NotFound()); return; }
        _figure = figure;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await Load(c);
        if (c.Error is not null) return PageResult.Fail(c.Error);
        var result = await c.Run(remove, _figure.Id);
        return result.Ok ? PageResult.Redirect(Here, "hint.figure_removed") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("figures.not_one").AddDialog(new Confirm("figures.remove_title", "figures.remove_question", "name", _figure.Name, "figures.not_one",
            Here + "/figures/" + _figure.Id + "/remove", Here));
    }
}
