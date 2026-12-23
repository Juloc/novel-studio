using System.Globalization;
using Base.Ui;

namespace NovelStudio.Studio;

/// <summary>Improving a finished chapter: its pieces, a page at a time, or only the unsure ones. A piece is changed on its own page.</summary>
[Page("/chapters/{id:guid}/edit", Words.WritePermission)]
public sealed class ImprovePage(ReadChapter readChapter, ReadPieces readPieces) : Page
{
    private const int PageSize = 50;

    private ChapterView _chapter = null!;
    private IReadOnlyList<PieceView> _pieces = [];
    private int _after;
    private bool _unsure;

    public override async ValueTask Load(PageContext c)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var chapter = await c.Run(readChapter, id);
        if (!chapter.Ok) { c.Fail(chapter.Error!); return; }
        _chapter = chapter.Value;
        _after = Math.Max(0, c.QueryInt("after") ?? 0);
        _unsure = c.Query("filter") == "unsure";
        var pieces = await c.Run(readPieces, new PiecesQuery(id, _after, PageSize, _unsure));
        if (!pieces.Ok) { c.Fail(pieces.Error!); return; }
        _pieces = pieces.Value;
    }

    public override void Define(PageBody page)
    {
        var here = "/chapters/" + _chapter.Id;
        page.Title("improve.title").SubOf(_chapter.Title).Back(here).Layout("narrow stack");
        if (Show.Running(_chapter.State)) page.Add(Notice.Info(_chapter.PlaySeconds is null ? "improve.not_yet" : "improve.remaking"));
        var all = here + "/edit";
        page.Add(new Chips("improve.filter", new Chip(all, "improve.all", !_unsure), new Chip(all + "?filter=unsure", "improve.unsure", _unsure, Count: _chapter.Unsure)));
        if (_pieces.Count == 0)
        {
            page.Add(new Card(null, new EmptyState(Ic.CheckCircle, _unsure ? "improve.none_unsure" : "improve.none", null)));
            return;
        }
        var query = (_unsure ? "&filter=unsure" : "") + (_after > 0 ? "&after=" + _after.ToString(CultureInfo.InvariantCulture) : "");
        var rows = _pieces.Select(IComponent (p) =>
        {
            var title = new Written((ref Html h, object? _) =>
            {
                ChapterPage.Speaker(p).Write(ref h);
                h.Text(" · ");
                h.T("mood." + p.Mood);
            });
            IComponent[] end = !p.Sure ? [Badge.Wait("improve.badge_unsure")] : !p.HasSound ? [Badge.Info("improve.badge_making")] : p.WrongSound ? [Badge.Wait("improve.badge_words")] : [];
            return new ListRow(null, title, new Text(ChapterPage.Spoken(p)), end) { Href = here + "/pieces/" + p.Id + (query.Length > 0 ? "?" + query[1..] : "") };
        });
        page.Add(new Card(null, new RowList(rows)) { Flush = true });
        page.Add(new Pager(_pieces.Count == PageSize ? all + "?after=" + _pieces[^1].Number.ToString(CultureInfo.InvariantCulture) + (_unsure ? "&filter=unsure" : "") : null));
    }
}
