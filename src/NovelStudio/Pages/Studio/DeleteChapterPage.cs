using Base.Ui;

namespace NovelStudio.Studio;

/// <summary>The question before a chapter goes, with its audio play.</summary>
[Page("/chapters/{id:guid}/delete", Words.WritePermission)]
public sealed class DeleteChapterPage(ReadChapter read, DeleteChapter delete) : Page
{
    private ChapterView _chapter = null!;

    public override async ValueTask Load(PageContext c)
    {
        var chapter = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);
        if (!chapter.Ok) { c.Fail(chapter.Error!); return; }
        _chapter = chapter.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(delete, c.RouteGuid("id") ?? Guid.Empty);
        return result.Ok ? PageResult.Redirect("/", "hint.chapter_deleted") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var here = "/chapters/" + _chapter.Id;
        page.Title("delete.title").AddDialog(new Confirm("delete.title", "delete.text", "title", _chapter.Title, "common.delete", here + "/delete", here) { IconName = Ic.Trash });
    }
}
