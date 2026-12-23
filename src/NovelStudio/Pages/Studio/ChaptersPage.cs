using Base.Ui;

namespace NovelStudio.Studio;

/// <summary>The start: the person's chapters, newest first, and the button for a new one.</summary>
[Page("/", Words.ReadPermission)]
public sealed class ChaptersPage(ReadChapters read) : Page
{
    private IReadOnlyList<ChapterHead> _chapters = [];
    private bool _canWrite;
    private Guid? _after;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows(Words.WritePermission);
        _after = c.QueryGuid("after");
        var result = await c.Run(read, new ChaptersQuery(_after, ChapterList.Size));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _chapters = result.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("chapters.title").Layout("narrow stack");
        if (_chapters.Count == 0 && _after is null)
        {
            page.Add(new Card(null, new EmptyState("headphones", "chapters.empty", "chapters.empty.text", _canWrite ? "/chapters/new" : null, "chapters.new")));
            return;
        }
        var list = ChapterList.Of(_chapters);
        // the first page follows the live stream; without script it reads itself again while something runs
        if (_after is null)
        {
            page.Add(new LiveRegion("list", "/parts/chapters", "/api/live/chapters", list));
            if (_chapters.Any(x => Show.Running(x.State))) page.Add(new NoScriptRefresh(10));
        }
        else page.Add(list);
        page.Add(new Pager(_chapters.Count == ChapterList.Size ? "/?after=" + _chapters[^1].Id : null));
        if (_canWrite) page.Add(new ActionBar(null, null, new LinkButton("/chapters/new", "chapters.new", ButtonKind.Primary) { IconName = Ic.Plus }));
    }
}

[Part("/parts/chapters", Words.ReadPermission)]
public sealed class ChaptersPart(ReadChapters read) : Part
{
    private IReadOnlyList<ChapterHead> _chapters = [];

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, new ChaptersQuery(null, ChapterList.Size));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _chapters = result.Value;
    }

    public override IComponent Define() => ChapterList.Of(_chapters);
}
