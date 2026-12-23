using System.Text;
using Base.Core;
using Base.Ui;

namespace NovelStudio.Studio;

/// <summary>
/// A new chapter: the story, the text (pasted, or read from a text file) and one button. Everything after it runs by itself, so the page leads straight to the chapter. A title left empty is taken from the
/// first line of the text. A text of 400,000 characters is sent as a form, so the page takes a large body.
/// </summary>
[Page("/chapters/new", Words.WritePermission, MaxBody = 4_000_000)]
public sealed class NewChapterPage(ReadStories readStories, CreateChapter create) : Page
{
    private const string Action = "/chapters/new", New = "new";
    private const int LongestFile = 1_600_000;

    private IReadOnlyList<StoryHead> _stories = [];
    private string _text = "";
    private string? _fileNote, _fileError;

    public override async ValueTask Load(PageContext c)
    {
        var stories = await c.Run(readStories, default);
        if (!stories.Ok) { c.Fail(stories.Error!); return; }
        _stories = stories.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await Load(c);
        // the file field stands in a form of its own: the text it holds is put into the big field, so it can be looked at before the button
        if (c.Request.HasFormContentType && c.Request.Form.Files.GetFile("file") is { } file)
        {
            await ReadFileAsync(file.OpenReadStream(), file.Length, c.Ct);
            return PageResult.Render();
        }
        var story = form.Get("story");
        var chosen = Guid.TryParse(story, out var id) ? id : (Guid?)null;
        var result = await c.Run(create, new NewChapter(form.Get("title"), form.Get("text"), chosen, form.Get("storyTitle"), form.Get("language")));
        return result.Ok ? PageResult.Redirect("/chapters/" + result.Value, "hint.chapter_made") : PageResult.From(result.Error!);
    }

    private async Task ReadFileAsync(Stream stream, long length, CancellationToken ct)
    {
        await using var _ = stream;
        if (length > LongestFile) { _fileError = "new.file_too_long"; return; }
        using var bytes = new MemoryStream();
        await stream.CopyToAsync(bytes, ct);
        var all = bytes.ToArray().AsSpan();
        if (all.StartsWith("\uFEFF"u8)) all = all[3..];
        string text;
        try { text = new UTF8Encoding(false, true).GetString(all); }
        catch (DecoderFallbackException) { _fileError = "new.file_not_text"; return; }
        if (text.Contains('\0') || text.Trim().Length == 0) { _fileError = "new.file_not_text"; return; }
        if (text.Replace("\r\n", "\n").Length > CreateChapter.LongestText) { _fileError = "new.file_too_long"; return; }
        _text = text;
        _fileNote = "new.file_read";
    }

    public override void Define(PageBody page)
    {
        page.Title("new.title").Back("/").Layout("narrow stack");
        // the text is the only thing needed: it comes first, with the button right under it; the rest comes by itself and stands folded below, in the same form
        var more = new List<IComponent> { new Muted("new.more_hint") };
        var stories = new List<Choice> { new(New, "new.story_new") };
        stories.AddRange(_stories.Select(s => new Choice(s.Id.ToString(), "", Text: s.Title)));
        var newest = _stories.Count > 0 ? _stories[0] : null;
        if (newest is not null) more.Add(new FormSelect("story", "new.story", Form, [.. stories], newest.Id.ToString()));
        else more.Add(new HiddenField("story", New));
        IComponent[] fresh =
        [
            new FormControl("storyTitle", "new.story_title", Form, maxLength: 200),
            new FormSelect("language", "new.language", Form, [new("de", "lang.de"), new("en", "lang.en")], "de"),
        ];
        more.Add(newest is not null ? new ShownWhen(Form, "story", [New], fresh) : new Group(fresh));
        more.Add(new FormControl("title", "new.chapter_title", Form, maxLength: 200));
        var text = new FormControl("text", "new.text", Form, ControlKind.Multiline, CreateChapter.LongestText, _text).Required().Autofocus();
        if (_fileNote is not null) page.Add(Notice.Ok(_fileNote));
        page.Add(new Form(Action,
            new Card(null, new El(Tag.Div, text, new El(Tag.Div, Button.Primary("new.make", "headphones")).Class("cluster")).Class("stack")),
            new FoldCard("new.more", new El(Tag.Div, [.. more]).Class("stack"))
            {
                // the story it will belong to is named on the closed part
                SubText = newest?.Title,
                SubKey = newest is null ? "new.story_new" : null,
                // a field in it that was refused must be seen
                Open = Form.Error("title") is not null || Form.Error("storyTitle") is not null || Form.Error("story") is not null,
            }));
        if (_fileError is not null) page.Add(Notice.Danger(_fileError));
        page.Add(new Card("new.file", new FileDrop(Action, "file") { Accept = ".txt,text/plain", TitleKey = "new.file_drop", HintKey = "new.file_hint", SubmitKey = "new.file_read_button", SendOnChoose = true }));
    }
}
