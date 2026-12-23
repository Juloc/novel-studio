namespace NovelStudio.Speaker;

public enum TrayState { Idle, Working, Paused }

/// <summary>What the icon beside the clock is drawn from: the same value twice is not drawn again.</summary>
public sealed record TrayPicture(TrayState State, int Percent, int Size);

/// <summary>The ring of the icon in a square of <paramref name="Size"/> pixels: a circle round its middle, filled clockwise from the top.</summary>
public sealed record Ring(double Size, double Thickness, double Radius, double Sweep, double EndX, double EndY, bool Large)
{
    public static Ring Of(int percent, int size)
    {
        var thickness = Math.Max(2, Math.Round(size * 0.14));
        var radius = (size - thickness) / 2;
        var sweep = Math.Clamp(percent, 0, 100) * 3.6;
        var angle = sweep * Math.PI / 180;
        return new(size, thickness, radius, sweep, size / 2.0 + radius * Math.Sin(angle), size / 2.0 - radius * Math.Cos(angle), sweep > 180);
    }
}

/// <summary>A chapter of the menu "speak next".</summary>
public sealed record TrayChapter(Guid Id, string Label);

/// <summary>What stands beside the clock: the icon's state, the tooltip and the menu (docs/PROGRAM.md).</summary>
public sealed record TrayView(TrayState State, int Percent, string Tooltip, string Head, string Pause, bool CanPause, bool CanDisconnect, IReadOnlyList<TrayChapter> Next)
{
    private const int MostTooltip = 127;

    public static TrayView Of(Texts t, View view, bool connected, bool paused)
    {
        var chapter = view.Work?.Chapter;
        var state = view.Kind switch
        {
            ViewKind.Speaking or ViewKind.Waiting or ViewKind.Setup or ViewKind.Moving => TrayState.Working,
            ViewKind.Paused or ViewKind.Game => TrayState.Paused,
            _ => TrayState.Idle,
        };
        var percent = state == TrayState.Idle ? 0
            : view.Setup is { } setup ? setup.Percent
            : view.Fraction is { } moved ? Texts.Percent(moved)
            : chapter?.Percent ?? 0;

        string tooltip, head;
        if (state == TrayState.Paused) tooltip = head = t.PausedHeading;
        else if (state == TrayState.Working && chapter is not null)
        {
            var amount = chapter.Translating ? $"{t.TagTranslating} · {t.Lines(chapter.Done, chapter.Total)}" : t.Sentences(chapter.Done, chapter.Total);
            tooltip = $"{t.Title(chapter.Chapter, chapter.Own)} · {amount} · {percent} %";
            head = chapter.Minutes is { } minutes ? $"{tooltip} · {t.TrayLeft(minutes)}" : tooltip;
        }
        else
        {
            head = view.Work?.Loading == true ? t.LoadingShort : view.Setup is not null || view.Fraction is not null ? $"{view.Heading} · {percent} %" : view.Heading;
            tooltip = "Novel Studio – " + head;
        }

        var own = (view.Work?.Next ?? []).Where(n => n.Own && n.Id is not null).ToList();
        var stories = own.Select(n => n.Novel).Distinct().Count() > 1;
        return new(state, percent, tooltip.Length > MostTooltip ? tooltip[..MostTooltip] : tooltip, head,
            paused ? t.ResumeButton : t.PauseButton, connected && view.Kind is not (ViewKind.Start or ViewKind.Address or ViewKind.Browser), connected,
            own.Select(n => new TrayChapter(n.Id!.Value, stories ? $"{t.ChapterName(n.Chapter)} · {n.Novel}" : t.ChapterName(n.Chapter))).ToList());
    }
}
