using System.Globalization;
using Base.Core;
using Base.Ui;

namespace NovelStudio.Studio;

/// <summary>One figure: the clips of its voice to listen to and choose, the description of the voice, and its name, sex and age.</summary>
[Page("/stories/{id:guid}/figures/{figure:guid}", Words.WritePermission, MaxBody = 8192)]
public sealed class FigurePage(ReadFigures read, ChooseClip choose, SetVoice voice, UpdateFigure update) : Page
{
    private FigureView _figure = null!;
    private Guid _story;

    public override async ValueTask Load(PageContext c)
    {
        _story = c.RouteGuid("id") ?? Guid.Empty;
        var figures = await c.Run(read, _story);
        if (!figures.Ok) { c.Fail(figures.Error!); return; }
        var figure = figures.Value.FirstOrDefault(f => f.Id == c.RouteGuid("figure"));
        if (figure is null) { c.Fail(Error.NotFound()); return; }
        _figure = figure;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        await Load(c);
        if (c.Error is not null) return PageResult.Fail(c.Error);
        var here = "/stories/" + _story + "/figures/" + _figure.Id;
        switch (form.Get("do"))
        {
            case "choose":
                var chosen = await c.Run(choose, new ClipChoice(_figure.Id, int.TryParse(form.Get("seed"), NumberStyles.None, CultureInfo.InvariantCulture, out var seed) ? seed : 0));
                return chosen.Ok ? PageResult.Redirect(here, "hint.voice_chosen") : PageResult.From(chosen.Error!);
            case "voice":
                var described = await c.Run(voice, new VoiceChange(_figure.Id, form.Get("description")));
                return described.Ok ? PageResult.Redirect(here, "hint.voice_described") : PageResult.From(described.Error!);
            default:
                var updated = await c.Run(update, new FigureChange(_figure.Id, form.Get("name"), form.Get("sex"), form.Get("age")));
                return updated.Ok ? PageResult.Redirect(here, "hint.figure_saved") : PageResult.From(updated.Error!);
        }
    }

    public override void Define(PageBody page)
    {
        var figure = _figure;
        var here = "/stories/" + _story + "/figures/" + figure.Id;
        if (figure.Number == 0) page.Title("narrator.name"); else page.TitleOf(figure.Name);
        page.Back("/stories/" + _story + "/voices").Layout("narrow stack");

        var clips = new List<IComponent>();
        if (figure.Seeds.Count == 0) clips.Add(Notice.Info("figure.no_clips"));
        // the chosen voice first and named at its title; each sample stands apart with its player and its button
        foreach (var (clip, n) in figure.Seeds.Select((clip, i) => (clip, (i + 1).ToString(CultureInfo.InvariantCulture))).OrderByDescending(x => x.clip.Seed == figure.Seed))
        {
            var chosen = figure.Seed == clip.Seed;
            var head = new List<IComponent> { new El(Tag.Strong, new Say("figure.clip", ("n", n))) };
            if (chosen) head.Add(Badge.Ok("voices.chosen"));
            var parts = new List<IComponent>
            {
                new El(Tag.Div, [.. head]).Class("cluster"),
                MediaPlayer.Audio("/studio/figures/" + figure.Id + "/clips/" + clip.Seed, figure.Name + " " + n),
            };
            if (!chosen) parts.Add(new El(Tag.Div, new PostButton(here, "figure.take") { Kind = ButtonKind.Tonal, IconName = Ic.Check, Fields = [("do", "choose"), ("seed", clip.Seed.ToString(CultureInfo.InvariantCulture))] }).Class("cluster"));
            clips.Add(new El(Tag.Div, [.. parts]).Class("stack").Class("s"));
        }
        page.Add(new Card("figure.voices", new El(Tag.Div, [.. clips]).Class("stack").Class("l")));

        page.Add(new Card("figure.description", new Form(here,
            new HiddenField("do", "voice"),
            new FormControl("description", "figure.description_label", Form, ControlKind.Multiline, SetVoice.LongestDescription, figure.Voice).Hint("figure.description_hint").Required(),
            new El(Tag.Div, Button.Primary("common.save", Ic.Check)).Class("cluster")) { Id = "voice-form" }));

        if (figure.Number == 0) return;
        var fields = new List<IComponent> { new HiddenField("do", "figure") };
        fields.AddRange(FigureForm.Fields(Form, figure.Name, figure.Sex, figure.Age));
        fields.Add(new El(Tag.Div, Button.Primary("common.save", Ic.Check)).Class("cluster"));
        page.Add(new Card("figure.facts", new Form(here, [.. fields]) { Id = "figure-form" }));
    }
}
