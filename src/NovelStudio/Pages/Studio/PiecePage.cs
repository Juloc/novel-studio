using System.Globalization;
using Base.Core;
using Base.Ui;

namespace NovelStudio.Studio;

/// <summary>One sentence: listen, who says it, how, and what is spoken; "speak again". A change is saved at once, and only this sentence (and the joined file) is made again.</summary>
[Page("/chapters/{id:guid}/pieces/{piece:guid}", Words.WritePermission, MaxBody = 16 * 1024)]
public sealed class PiecePage(ReadPiece read, SetPiece set, SpeakAgain again) : Page
{
    private PieceEdit _piece = null!;
    private Guid _chapter;
    private string _back = "/", _action = "/";

    public override async ValueTask Load(PageContext c)
    {
        _chapter = c.RouteGuid("id") ?? Guid.Empty;
        var piece = await c.Run(read, new PieceKey(_chapter, c.RouteGuid("piece") ?? Guid.Empty));
        if (!piece.Ok) { c.Fail(piece.Error!); return; }
        _piece = piece.Value;
        // back to the list where the person came from: the filter and the page are kept
        var query = new List<string>();
        if (c.Query("filter") == "unsure") query.Add("filter=unsure");
        if (c.QueryInt("after") is > 0 and var after) query.Add("after=" + after.ToString(CultureInfo.InvariantCulture));
        var keep = query.Count > 0 ? "?" + string.Join('&', query) : "";
        _back = "/chapters/" + _chapter + "/edit" + keep;
        _action = "/chapters/" + _chapter + "/pieces/" + _piece.Id + keep;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await Load(c);
        if (c.Error is not null) return PageResult.Fail(c.Error);
        if (form.Get("do") == "again")
        {
            var spoken = await c.Run(again, _piece.Id);
            return spoken.Ok ? PageResult.Redirect(_back, "hint.piece_again") : PageResult.From(spoken.Error!);
        }
        var figure = int.TryParse(form.Get("figure"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : _piece.Figure;
        var mood = form.Get("mood");
        var text = form.Get("text").Trim();
        var changed = figure != _piece.Figure || mood != _piece.Mood || text != _piece.Text;
        var result = await c.Run(set, new PieceChange(_piece.Id, figure, mood, text));
        return result.Ok ? PageResult.Redirect(_back, changed ? "hint.piece_saved" : "hint.piece_kept") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var figures = _piece.Figures.Select(f => f.Number == 0 ? new Choice("0", "narrator.name") : new Choice(f.Number.ToString(CultureInfo.InvariantCulture), "", Text: f.Name)).ToArray();
        var moods = Words.Moods.Select(m => new Choice(m, "mood." + m)).ToArray();
        page.Title("piece.title").AddDialog(new FormDialog<object?>("piece.title", _action, _back, null, _ =>
        [
            _piece.HasSound ? MediaPlayer.Audio("/studio/pieces/" + _piece.Id + "/sound", _piece.Text.Length > 60 ? _piece.Text[..60] : _piece.Text) : Notice.Info("piece.no_sound"),
            new FormSelect("figure", "piece.figure", Form, figures, _piece.Figure.ToString(CultureInfo.InvariantCulture)),
            new FormSelect("mood", "piece.mood", Form, moods, _piece.Mood),
            new FormControl("text", "piece.text", Form, ControlKind.Multiline, SetPiece.LongestPiece, _piece.Text).Hint("piece.text_hint").Required(),
            // in the body, with its words: in the foot of a phone it would be a bare sign
            new El(Tag.Div,
                new Button("piece.again", ButtonKind.Tonal) { FormId = "piece-form", Name = "do", Value = "again", IconName = Ic.Refresh },
                new LinkButton("/stories/" + _piece.Story + "/figures/new", "figures.add", ButtonKind.Quiet) { IconName = Ic.Plus }).Class("cluster"),
        ])
        {
            FormId = "piece-form",
        });
    }
}
