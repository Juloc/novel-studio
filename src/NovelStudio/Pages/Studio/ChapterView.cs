using System.Globalization;
using Base.Ui;

namespace NovelStudio.Studio;

/// <summary>The progress of a running chapter: the steps with their real progress, and what it waits for in plain words.</summary>
internal static class Progress
{
    private static readonly (string Key, double Weight, string State)[] Way =
    [
        ("text", 1, Words.Splitting), ("figures", 1, Words.Figures), ("speakers", 2, Words.Labelling), ("voices", 3, Words.Voices), ("speaking", 6, Words.Speaking), ("mixing", 1, Words.Mixing),
    ];

    // only for a chapter that is or was translated
    private const double TranslatingWeight = 3;

    /// <summary>What the region of the page holds. A chapter that is over says "done" (or "failed"), which makes the page read itself again.</summary>
    public static IComponent Of(ChapterView chapter, DateTimeOffset now)
    {
        var here = "/chapters/" + chapter.Id;
        if (!Show.Running(chapter.State)) return new JobPanel(new JobProgress("done", null, 0, 0, null), here, here);
        var parts = new List<IComponent> { new JobPanel(Steps(chapter.Way, now), here) { Live = false } };
        if (Waiting(chapter, now) is { } waiting) parts.Add(waiting);
        var panel = new El(Tag.Div, [.. parts]).Class("stack");
        return chapter.State == Words.Checking ? panel.Class("checking") : panel;
    }

    /// <summary>The whole percent of the way that is done, for the bar in the list: the same number the page of the chapter shows.</summary>
    public static int Percent(ChapterWay way) => (int)Math.Round(Steps(way, DateTimeOffset.UnixEpoch).Fraction * 100);

    private static StepJobView Steps(ChapterWay way, DateTimeOffset now)
    {
        (string Key, double Weight, string State)[] steps = way.ToTranslate > 0 ? [("translating", TranslatingWeight, Words.Translating), .. Way] : Way;
        var defs = steps.Select(s => new JobStepDef(s.Key, s.Weight));
        if (way.State == Words.Checking) defs = defs.Append(new JobStepDef("you", 1e-9));
        var view = new StepJobView(defs);
        var seq = 0L;
        foreach (var step in steps)
        {
            if (step.State == way.State)
            {
                view.Apply(new JobEvent(++seq, now, "step", step.Key, "running"));
                var (done, total) = step.State switch
                {
                    Words.Translating => (way.Translated, way.ToTranslate),
                    Words.Labelling => (way.Asked, way.Ai == Words.AiPending ? way.Spoken : 0),
                    Words.Voices => (way.Voiced, way.Voices),
                    Words.Speaking => (way.Sounds, way.Pieces),
                    _ => (0, 0),
                };
                if (total > 0) view.Apply(new JobEvent(++seq, now, "progress", step.Key, Done: done, Total: total, Unit: ""));
                break;
            }
            view.Apply(new JobEvent(++seq, now, "step", step.Key, "done"));
            // while it waits for the person nothing runs: the figures are done, the speakers are not started
            if (way.State == Words.Checking && step.State == Words.Figures)
            {
                // the panel takes its heading from the step that runs: one without weight that only says whose turn it is (its row is hidden, ChapterPage.css)
                view.Apply(new JobEvent(++seq, now, "step", "you", "running"));
                break;
            }
        }
        return view;
    }

    private static IComponent? Waiting(ChapterView chapter, DateTimeOffset now)
    {
        if (chapter.State == Words.Checking) return Notice.Info(new T("wait.figures"));
        if (chapter.State == Words.Translating && chapter.TranslateBy == Words.ByPc)
        {
            if (chapter.PcWorking) return Notice.Info(new T("wait.translating"));
            return chapter.PcSeen ? Notice.Info(new T("wait.translate_queue")) : Notice.Warn(new T("wait.pc"));
        }
        if (chapter.AiWait is { } until && until > now)
            return Notice.Info(new Written((ref Html h, object? _) => h.T("wait.ai", ("time", h.StampText(until)))));
        if (chapter.State is not (Words.Voices or Words.Speaking or Words.Mixing)) return null;
        if (chapter.PcWorking) return Notice.Info(new T("wait.working"));
        return chapter.PcSeen ? Notice.Info(new T("wait.queue")) : Notice.Warn(new T("wait.pc"));
    }
}

/// <summary>Who translated the chapter, and for one the PC translates or translated the button that hands it to Claude instead.</summary>
internal static class Translation
{
    public static IComponent? Of(ChapterView chapter, bool canWrite)
    {
        var here = "/chapters/" + chapter.Id;
        var translated = chapter.HasOriginal && chapter.State != Words.Translating;
        var button = canWrite && chapter.CanUseClaude
            ? new El(Tag.Div, new PostButton(here, "translate.with_claude") { Kind = ButtonKind.Tonal, Mini = false, IconName = "spark", Fields = [("do", "claude")] }).Class("cluster")
            : null;
        if (!translated) return button is null || chapter.State == Words.Failed ? null : new Card(null, button);
        var parts = new List<IComponent> { new El(Tag.P, new T(chapter.TranslateBy == Words.ByPc ? "translate.by_pc" : "translate.by_claude")) };
        if (button is not null) parts.AddRange([new Muted("translate.again_warning"), button]);
        return new Card(null, new El(Tag.Div, [.. parts]).Class("stack"));
    }
}

/// <summary>
/// The translated text of a chapter that has no audio play yet, so it can be judged before the PC speaks: its first lines, and the whole text in place. The button is a plain link to the text's own page;
/// with script ChapterPage.js puts the part here instead (the base writes its first page into the template with the page).
/// </summary>
internal static class TranslatedText
{
    public const string Id = "translated-text";

    private static readonly Attr Preview = Attr.Data("preview");

    public static string Address(Guid chapter) => "/parts/chapters/" + chapter + "/text";

    public static IComponent? Of(ChapterView chapter)
    {
        if (chapter.PlaySeconds is not null || chapter.Preview.Count == 0) return null;
        List<IComponent> start = [.. Paragraphs(chapter.Preview)];
        if (!chapter.PreviewCut) return new Card("translate.text_title", new El(Tag.Div, [.. start]).Class("stack")) { Id = Id };
        start.Add(new El(Tag.Div, new LinkButton(Address(chapter.Id) + "?open=1", "translate.show_all", ButtonKind.Tonal) { IconName = Ic.Down }).Class("cluster"));
        return new Card("translate.text_title",
            new El(Tag.Div, [.. start]).Class("stack").Set(Preview, ""),
            new El(Tag.Template, new Deferred(Address(chapter.Id), 400) { Uses = ["c/Pager.js"] })) { Id = Id };
    }

    // the base's text of data: written encoded, wraps long words; never cut here (the lines are cut before)
    public static IEnumerable<IComponent> Paragraphs(IEnumerable<string> lines) => lines.Select(IComponent (line) => new MoreText(line) { MinLength = int.MaxValue });
}

/// <summary>What the live region of a chapter's page holds: the progress, while it runs what was translated and, from the end of the figures step on, the figures.</summary>
internal static class ChapterLive
{
    public static IComponent Of(ChapterView chapter, DateTimeOffset now, bool canWrite, FormState form)
    {
        var parts = new List<IComponent> { Progress.Of(chapter, now) };
        if (Show.Running(chapter.State))
        {
            if (TranslatedText.Of(chapter) is { } text) parts.Add(text);
            if (Translation.Of(chapter, canWrite) is { } translation) parts.Add(translation);
            if (chapter.Listed) parts.Add(FigureCheck.Of(chapter, canWrite, form));
        }
        return new El(Tag.Div, [.. parts]).Class("stack");
    }
}

[Part("/parts/chapters/{id:guid}", Words.ReadPermission)]
public sealed class ChapterProgressPart(ReadChapter read, TimeProvider clock) : Part
{
    private ChapterView? _chapter;
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _chapter = result.Value;
        _canWrite = c.Allows(Words.WritePermission);
    }

    public override IComponent Define() => ChapterLive.Of(_chapter!, clock.GetUtcNow(), _canWrite, FormState.New());
}
