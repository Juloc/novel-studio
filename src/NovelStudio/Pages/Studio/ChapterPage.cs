using System.Globalization;
using Base.Ui;
using Base.Web;
using Base.Web.Settings;

namespace NovelStudio.Studio;

/// <summary>
/// One chapter. While it runs: the steps with their progress, live. When there is an audio play: the player, the download and the text piece by piece, where a press on a piece jumps to it
/// (ChapterPage.js marks the one being heard). What went wrong is said with the way to fix it.
/// </summary>
[Page("/chapters/{id:guid}", Words.ReadPermission)]
public sealed class ChapterPage(ReadChapter readChapter, ReadPieces readPieces, ReadAiState readAi, RestartAi restart, RetryChapter retry, TranslateChapter translate,
    TranslateWithClaude claude, ConfirmFigures confirm, SaveSettings settings, TimeProvider clock) : Page
{
    private const int PageSize = 60;

    private ChapterView _chapter = null!;
    private IReadOnlyList<PieceView> _pieces = [];
    private bool _canWrite, _canAllow, _aiOn;
    private int _after;
    private DateTimeOffset _now;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows(Words.WritePermission);
        _now = clock.GetUtcNow();
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var chapter = await c.Run(readChapter, id);
        if (!chapter.Ok) { c.Fail(chapter.Error!); return; }
        _chapter = chapter.Value;
        _canAllow = c.Allows(Words.WorkerPermission);
        // only a notice about the AI needs to know how it stands now
        if (_chapter.Ai is Words.AiOff or Words.AiStopped)
        {
            var ai = await c.Run(readAi, default);
            if (!ai.Ok) { c.Fail(ai.Error!); return; }
            _aiOn = ai.Value is { Configured: true, Enabled: true };
        }
        if (_chapter.PlaySeconds is null) return;
        _after = Math.Max(0, c.QueryInt("after") ?? 0);
        var pieces = await c.Run(readPieces, new PiecesQuery(id, _after, PageSize));
        if (!pieces.Ok) { c.Fail(pieces.Error!); return; }
        _pieces = pieces.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        if (form.Get("do") == "wait")
        {
            var on = form.Get("wait") == "1";
            var saved = await c.Run(settings, new SaveSettingsInput([SettingChange.Flag(Words.WaitSetting, on)]));
            // switched off while this chapter waits: it goes on
            if (saved.Ok && !on) saved = await c.Run(confirm, id);
            return saved.Ok ? PageResult.Redirect("/chapters/" + id, "hint.wait_saved") : PageResult.From(saved.Error!);
        }
        var (result, hint) = form.Get("do") switch
        {
            "ai" => (await c.Run(restart, id), "hint.ai_again"),
            "confirm" => (await c.Run(confirm, id), "hint.figures_go"),
            "translate" => (await c.Run(translate, id), "hint.translating"),
            "claude" => (await c.Run(claude, id), "hint.translating"),
            _ => (await c.Run(retry, id), "hint.retry"),
        };
        return result.Ok ? PageResult.Redirect("/chapters/" + id, hint) : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var chapter = _chapter;
        var here = "/chapters/" + chapter.Id;
        page.TitleOf(chapter.Title).SubOf(chapter.StoryTitle).Back("/").Layout("narrow stack");
        if (chapter.State == Words.Failed)
        {
            var key = chapter.Error == "translate" && chapter.TranslateBy == Words.ByPc ? "failed.translate_pc"
                : chapter.Error is "lost" or "job" or "translate" ? "failed." + chapter.Error : "failed.other";
            var parts = new List<IComponent> { Notice.Danger(new T(key)) };
            if (_canWrite)
            {
                IComponent again = new PostButton(here, "chapter.retry") { Kind = ButtonKind.Primary, Mini = false, IconName = Ic.Refresh, Fields = [("do", "retry")] };
                // a translation the PC could not do can go to Claude instead
                if (chapter.Error == TranslateJob.Failure && chapter.CanUseClaude)
                    again = new El(Tag.Div, again, new PostButton(here, "translate.with_claude") { Kind = ButtonKind.Tonal, Mini = false, IconName = "spark", Fields = [("do", "claude")] }).Class("cluster");
                parts.Add(again);
            }
            page.Add(new Card("chapter.failed", new El(Tag.Div, [.. parts]).Class("stack")));
        }
        else if (Show.Running(chapter.State))
            {
            // what a part that arrives later needs: a card brings no scripts of its own
            page.Add(new PartScripts());
            page.Add(new LiveRegion("chapter", "/parts/chapters/" + chapter.Id, "/api/live/chapters", ChapterLive.Of(chapter, _now, _canWrite, Form)));
        }
        if (chapter.Foreign && _canWrite && chapter.Error != "translate")          // there "try again" translates
            page.Add(new Card(null, new El(Tag.Div, Notice.Warn(new T("translate.foreign")),
                new El(Tag.Div, new PostButton(here, "translate.button_" + chapter.Language) { Kind = ButtonKind.Primary, Mini = false, IconName = "spark", Fields = [("do", "translate")] }).Class("cluster")).Class("stack")));
        if (chapter.PlaySeconds is null)
        {
            if (!Show.Running(chapter.State) && TranslatedText.Of(chapter) is { } text) page.Add(text);
            if (!Show.Running(chapter.State) && Translation.Of(chapter, _canWrite) is { } translation) page.Add(translation);
            AiNotice(page, here);
        }
        if (chapter.PlaySeconds is { } seconds)
        {
            var src = "/studio/chapters/" + chapter.Id + "/play";
            page.Add(new Card(null, new El(Tag.Div,
                new Muted(new Written((ref Html h, object? _) => h.T("chapter.length", ("length", Show.Length(seconds))))),
                MediaPlayer.Audio(src, chapter.Title),
                new El(Tag.Div, new LinkButton(src + "?download=1", "common.download", ButtonKind.Tonal) { IconName = "download" }).Class("cluster")).Class("stack")));
            if (!Show.Running(chapter.State) && Translation.Of(chapter, _canWrite) is { } by) page.Add(by);
            AiNotice(page, here);
            if (chapter.Listed && !Show.Running(chapter.State)) page.Add(FigureCheck.Of(chapter, _canWrite, Form));
            if (chapter.WrongSound > 0) page.Add(Notice.Warn(new Written((ref Html h, object? _) => h.Plural("chapter.wrong_sound", chapter.WrongSound))));
            Transcript(page, here);
        }
        // a chapter without a play has its figures too (it failed later)
        if (chapter.PlaySeconds is null && chapter.Listed && !Show.Running(chapter.State)) page.Add(FigureCheck.Of(chapter, _canWrite, Form));
        var actions = new List<IComponent>();
        if (_canWrite && chapter.PlaySeconds is not null) actions.Add(new LinkButton(here + "/edit", "chapter.improve", ButtonKind.Primary) { IconName = Ic.Edit });
        actions.Add(new LinkButton("/stories/" + chapter.Story + "/voices", "voices.title", ButtonKind.Quiet) { IconName = "volume" });
        // a plain key, not a red one: base puts every red action behind the three dots, and this one only leads to the question
        if (_canWrite) actions.Add(new LinkButton(here + "/delete", "common.delete", ButtonKind.Quiet) { IconName = Ic.Trash });
        page.Add(new ActionBar(null, null, [.. actions]));
    }

    private sealed class PartScripts : IComponent
    {
        public void Write(ref Html h)
        {
            h.Use("kit.js");
            h.Use("c/DialogHost.js");
            h.Use("c/AutoSave.js");
            // the round key of a figure's row on a phone, also when the figures arrive later
            h.Use("c/RowKeys.css");
            // the translated text that may arrive with the region: its whole text is a part with a pager
            h.Use("c/Pager.js");
        }
    }

    // the AI was off or not allowed: why, the way to fix it and another try
    private void AiNotice(PageBody page, string here)
    {
        if (_chapter.Ai is not (Words.AiOff or Words.AiStopped) || Show.Running(_chapter.State) && _chapter.State is Words.Splitting or Words.Figures) return;
        // what the chapter got without the AI, and only the way to what is still missing now
        var byName = _chapter.Figured > 0;
        var allowed = _chapter.LargeOrders;
        var key = _chapter.AiNote switch
        {
            "ai_off" => byName ? "ai.off_partly" : "ai.off",
            "ai_orders_off" or "ai_order_too_large" => byName ? "ai.off_partly" : "ai.not_allowed",
            _ => "ai.stopped",
        };
        var buttons = new List<IComponent>();
        if (_chapter.AiNote is "ai_off" or "ai_orders_off" or "ai_order_too_large")
        {
            if (!_aiOn) buttons.Add(new LinkButton("/settings/ai", "ai.open_settings", ButtonKind.Quiet) { IconName = "sliders" });
            else if (!allowed && _canAllow) buttons.Add(new LinkButton("/settings/worker", "ai.open_allow", ButtonKind.Quiet) { IconName = "sliders" });
        }
        if (_canWrite && !Show.Running(_chapter.State)) buttons.Add(new PostButton(here, "ai.again") { Kind = ButtonKind.Tonal, Mini = false, IconName = "spark", Fields = [("do", "ai")] });
        page.Add(new Card(null, new El(Tag.Div, Notice.Warn(new T(key)), new El(Tag.Div, [.. buttons]).Class("cluster")).Class("stack")));
    }

    private void Transcript(PageBody page, string here)
    {
        if (_pieces.Count == 0) return;
        var rows = _pieces.Select(IComponent (p) =>
        {
            var line = new Text(Spoken(p));
            return p.PlayStart is { } start
                ? new ListRow(null, Speaker(p), line) { Href = "/studio/chapters/" + _chapter.Id + "/play#t=" + start.ToString("0.##", CultureInfo.InvariantCulture) }
                : new ListRow(null, Speaker(p), line);
        });
        page.Add(new Card("chapter.text", new RowList(rows)) { Flush = true });
        page.Add(new Pager(_pieces.Count == PageSize ? here + "?after=" + _pieces[^1].Number : null));
    }

    internal static IComponent Speaker(PieceView piece) => piece.Figure is > 0 && piece.Speaker is { } name ? new Text(name) : new T("narrator.name");

    // speech and thought are shown as such; the marks of the text are not part of what is spoken
    internal static string Spoken(PieceView piece) => piece.Kind switch { Words.Speech => "„" + piece.Text + "“", Words.Thought => "‚" + piece.Text + "‘", _ => piece.Text };
}

/// <summary>
/// The whole translated text, asked when the person opens it, in bounded pages (the base's pager asks the next). <c>open=1</c> is the plain link of a page without script: the same text with a way back.
/// </summary>
[Part("/parts/chapters/{id:guid}/text", Words.ReadPermission)]
public sealed class ChapterTextPart(ReadTranslatedText read) : Part
{
    private TextPage _text = null!;
    private Guid _id;
    private int _after;
    private bool _alone;

    public override string? TitleKey => "translate.text_title";

    public override async ValueTask Load(PageContext c)
    {
        _id = c.RouteGuid("id") ?? Guid.Empty;
        _after = Math.Max(0, c.QueryInt("after") ?? 0);
        _alone = c.QueryFlag("open") == true;
        var result = await c.Run(read, new TextQuery(_id, _after));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _text = result.Value;
    }

    public override IComponent Define()
    {
        var lines = TranslatedText.Paragraphs(_text.Lines);
        var next = _text.Next is { } from ? TranslatedText.Address(_id) + "?after=" + from.ToString(CultureInfo.InvariantCulture) : null;
        var pager = new Pager(next is null ? null : _alone ? next + "&open=1" : next) { Part = next };
        // a following page: its lines and the next pager side by side, the pager of the base moves them into the first one's list
        if (_after > 0 && !_alone) return new El(Tag.Div, [.. lines, pager]);
        var parts = new List<IComponent> { new El(Tag.Div, [.. lines]).Class("stack"), pager };
        if (_alone) parts.Add(new El(Tag.Div, new LinkButton("/chapters/" + _id, "common.back", ButtonKind.Quiet) { IconName = Ic.Left }).Class("cluster"));
        return new El(Tag.Div, [.. parts]).Class("stack");
    }
}
