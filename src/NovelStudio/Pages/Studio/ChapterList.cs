using System.Globalization;
using Base.Core;
using Base.Ui;

namespace NovelStudio.Studio;

/// <summary>The rows of the person's chapters: newest first, each labelled with its story, with its state in words, its length when done and a bar while it runs.</summary>
internal static class ChapterList
{
    public const int Size = 30;

    public static IComponent Of(IReadOnlyList<ChapterHead> chapters) =>
        new Card(null, new RowList([.. chapters.Select(Row)])) { Flush = true };

    private static IComponent Row(ChapterHead chapter)
    {
        var running = Show.Running(chapter.State);
        var (lead, tone) = chapter.State switch { Words.Done => ("headphones", (string?)null), Words.Failed => (Ic.Alert, "danger"), Words.Checking => (Ic.User, null), _ => ("clock", null) };
        IComponent sub = new Written((ref Html h, object? _) =>
        {
            h.Text(chapter.StoryTitle);
            h.Text(" · ");
            if (chapter.State == Words.Done && chapter.Seconds is { } seconds) h.T("chapter.length", ("length", Show.Length(seconds)));
            else h.T(Show.StateKey(chapter.State));
        });
        var badge = chapter.State switch { Words.Done => Badge.Ok("badge.done"), Words.Failed => Badge.Fail("badge.failed"), Words.Checking => Badge.Wait("badge.yours"), _ => Badge.Wait("badge.running") };
        return new ListRow(new Lead(lead, tone), new Text(chapter.Title), sub, badge)
        {
            Href = "/chapters/" + chapter.Id,
            Extra = running ? [new Meter(Progress.Percent(chapter.Way), 100) { LabelKey = "chapter.progress" }] : null,
        };
    }
}
