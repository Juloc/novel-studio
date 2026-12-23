using System.Globalization;
using Base.Ui;

namespace NovelStudio.Studio;

/// <summary>The progress of a running chapter: the six steps with their real progress, and what it waits for in plain words.</summary>
internal static class Progress
{
    private static readonly (string Key, double Weight, string State)[] Steps =
    [
        ("text", 1, Words.Splitting), ("figures", 1, Words.Figures), ("speakers", 2, Words.Labelling), ("voices", 3, Words.Voices), ("speaking", 6, Words.Speaking), ("mixing", 1, Words.Mixing),
    ];

    /// <summary>What the region of the page holds. A chapter that is over says "done" (or "failed"), which makes the page read itself again.</summary>
    public static IComponent Of(ChapterView chapter, DateTimeOffset now)
    {
        var here = "/chapters/" + chapter.Id;
        if (!Show.Running(chapter.State)) return new JobPanel(new JobProgress("done", null, 0, 0, null), here, here);
        var view = new StepJobView(Steps.Select(s => new JobStepDef(s.Key, s.Weight)));
        var seq = 0L;
        foreach (var step in Steps)
        {
            if (step.State == chapter.State)
            {
                view.Apply(new JobEvent(++seq, now, "step", step.Key, "running"));
                var (done, total) = step.State switch
                {
                    Words.Labelling => (chapter.Asked, chapter.Ai == Words.AiPending ? chapter.Spoken : 0),
                    Words.Voices => (chapter.Voiced, chapter.Voices),
                    Words.Speaking => (chapter.Sounds, chapter.Pieces),
                    _ => (0, 0),
                };
                if (total > 0) view.Apply(new JobEvent(++seq, now, "progress", step.Key, Done: done, Total: total, Unit: ""));
                break;
            }
            view.Apply(new JobEvent(++seq, now, "step", step.Key, "done"));
        }
        var parts = new List<IComponent> { new JobPanel(view, here) { Live = false } };
        if (Waiting(chapter, now) is { } waiting) parts.Add(waiting);
        return new El(Tag.Div, [.. parts]).Class("stack");
    }

    private static IComponent? Waiting(ChapterView chapter, DateTimeOffset now)
    {
        if (chapter.AiWait is { } until && until > now)
            return Notice.Info(new Written((ref Html h, object? _) => h.T("wait.ai", ("time", h.StampText(until)))));
        if (chapter.State is not (Words.Voices or Words.Speaking or Words.Mixing)) return null;
        if (chapter.PcWorking) return Notice.Info(new T("wait.working"));
        return chapter.PcSeen ? Notice.Info(new T("wait.queue")) : Notice.Warn(new T("wait.pc"));
    }
}

[Part("/parts/chapters/{id:guid}", Words.ReadPermission)]
public sealed class ChapterProgressPart(ReadChapter read, TimeProvider clock) : Part
{
    private ChapterView? _chapter;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _chapter = result.Value;
    }

    public override IComponent Define() => Progress.Of(_chapter!, clock.GetUtcNow());
}
