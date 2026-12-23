using Base.Ui;

namespace NovelStudio.Studio;

/// <summary>Every figure of a story with its voice; a figure's page holds the choice.</summary>
[Page("/stories/{id:guid}/voices", Words.ReadPermission)]
public sealed class VoicesPage(ReadStory readStory, ReadFigures readFigures) : Page
{
    private StoryHead _story = null!;
    private IReadOnlyList<FigureView> _figures = [];
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows(Words.WritePermission);
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var story = await c.Run(readStory, id);
        if (!story.Ok) { c.Fail(story.Error!); return; }
        _story = story.Value;
        var figures = await c.Run(readFigures, id);
        if (!figures.Ok) { c.Fail(figures.Error!); return; }
        _figures = figures.Value;
    }

    public override void Define(PageBody page)
    {
        var here = "/stories/" + _story.Id;
        page.Title("voices.title").SubOf(_story.Title).Back("/").Layout("narrow stack");
        var rows = _figures.Select(IComponent (f) =>
        {
            var name = f.Number == 0 ? (IComponent)new T("narrator.name") : new Text(f.Name);
            var sub = new Written((ref Html h, object? _) =>
            {
                h.T("sex." + f.Sex);
                h.Text(" · ");
                h.T("age." + f.Age);
                if (f.Role.Length > 0) { h.Text(" · "); h.Text(f.Role); }
            });
            var badge = f.Seed is not null ? Badge.Ok("voices.chosen") : f.Seeds.Count > 0 ? Badge.Wait("voices.choose") : Badge.Neutral("voices.not_yet");
            return new ListRow(new Lead("volume"), name, sub, badge) { Href = _canWrite ? here + "/figures/" + f.Id : null };
        });
        page.Add(new Card(null, new RowList(rows)) { Flush = true });
        if (_canWrite) page.Add(new ActionBar(null, null, new LinkButton(here + "/figures/new", "figures.add", ButtonKind.Primary) { IconName = Ic.Plus }));
    }
}
