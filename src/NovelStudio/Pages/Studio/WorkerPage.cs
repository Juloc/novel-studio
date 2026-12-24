using System.Globalization;
using Base.Core;
using Base.Ui;
using Base.Web.Settings;

namespace NovelStudio.Studio;

/// <summary>
/// The administrator's "Sprechprogramm": the download of the program for the PC (while none is connected, with the three steps), then each connected program with what it says now (the same setup numbers as in its
/// window, or the chapter it speaks), and whether large AI jobs are allowed, since base has no field for that setting.
/// The program sends the browser here from its own address after *Allow*, another site to the browser, which withholds the <c>SameSite=Strict</c> cookie: base bounces such a visit once, so the person stays signed in.
/// </summary>
[Page("/settings/worker", Words.WorkerPermission, MaxBody = 4096, BounceCrossSite = true)]
public sealed class WorkerPage(ReadSpeakers read, ReadInstallationSettings readSettings, SaveInstallationSettings save, SpeakerProgram program) : Page
{
    private const string Here = "/settings/worker";
    private const int OrderCalls = 1000;

    private IReadOnlyList<SpeakingProgram> _programs = [];
    private bool _allowed, _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        var programs = await c.Run(read, default);
        if (!programs.Ok) { c.Fail(programs.Error!); return; }
        _programs = programs.Value;
        _canWrite = c.Allows(Words.WritePermission);
        var settings = await c.Run(readSettings, default);
        if (!settings.Ok) { c.Fail(settings.Error!); return; }
        _allowed = int.TryParse(settings.Value.GetValueOrDefault("ai.order_calls"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var on = form.Get("allow") == "1";
        var change = on ? new SettingChange("ai.order_calls", OrderCalls.ToString(CultureInfo.InvariantCulture)) : SettingChange.Reset("ai.order_calls");
        var saved = await c.Run(save, new SaveSettingsInput([change]));
        return saved.Ok ? PageResult.Redirect(Here, on ? "hint.orders_on" : "hint.orders_off") : PageResult.From(saved.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("worker.title").Back("/settings").Layout("narrow stack");
        page.Add(new LiveRegion(Speakers.Region, "/parts/speakers", "/api/live/speakers", SpeakerList.Of(_programs, program.Carried, _canWrite)));
        page.Add(new Card("worker.orders", new Form(Here,
            new HiddenField("do", "orders"),
            new FormSwitch("allow", "worker.orders_switch", Form, _allowed, "worker.orders_hint"),
            new El(Tag.Div, Button.Primary("common.save", Ic.Check)).Class("cluster"))));
    }
}

/// <summary>What the speaking program's part of the page shows: the download while no program is connected, else a card per program. The page writes it, and its part again when a program says something new.</summary>
internal static class SpeakerList
{
    public static El Of(IReadOnlyList<SpeakingProgram> programs, bool carried, bool canWrite) =>
        new El(Tag.Div, [.. programs.Count == 0 ? Start(carried) : Connected(programs, carried, canWrite)]).Class("stack");

    private static List<IComponent> Start(bool carried)
    {
        var parts = new List<IComponent> { new Muted("worker.intro") };
        if (!carried) parts.Add(Notice.Warn("worker.no_program"));
        else
        {
            parts.Add(new El(Tag.Div, new LinkButton(ProgramRoutes.Download, "worker.download", ButtonKind.Primary) { IconName = Ic.Download }).Class("cluster"));
            parts.Add(new El(Tag.Div, new El(Tag.P, new T("worker.step1")), new El(Tag.P, new T("worker.step2")), new El(Tag.P, new T("worker.step3"))));
            parts.Add(new Muted("worker.unsigned"));
        }
        return [new Card("worker.title", new El(Tag.Div, [.. parts]).Class("stack"))];
    }

    private static List<IComponent> Connected(IReadOnlyList<SpeakingProgram> programs, bool carried, bool canWrite)
    {
        var parts = new List<IComponent>();
        foreach (var p in programs) parts.Add(new Card("worker.pc", Body(p, canWrite)) { Action = StateOf(p) });
        // the download stays as a quiet line, for another PC or a new install
        parts.Add(carried
            ? new El(Tag.Div, new LinkButton(ProgramRoutes.Download, "worker.download_again", ButtonKind.Quiet) { IconName = Ic.Download, Mini = true }).Class("cluster")
            : new Muted("worker.no_program"));
        return parts;
    }

    private static El Body(SpeakingProgram p, bool canWrite)
    {
        var parts = new List<IComponent> { new El(Tag.P, new El(Tag.Strong, new Text(SpeakerConnectPage.PcName(p.Name)))) };
        var away = p.Seen is not null && !p.Lately;
        // nothing said yet: the program waits for the person in its own window
        if (p.Phase is null && !away) parts.Add(new Muted("worker.choose"));
        if (p.Lately && (p.Phase == Speakers.Setup || (p.Phase == Speakers.Paused && p.Parts is not null))) Setup(parts, p);
        if (p.Lately && p.Phase == Speakers.Waiting) parts.Add(new Muted("worker.waiting.why"));
        if (p.Lately && p.Phase == Speakers.Paused) parts.Add(new Muted("worker.paused.why"));
        if (p.Lately && p.Phase == Speakers.Working && p.Current is { Total: > 0 } chapter) Speaking(parts, chapter);
        // only the known words are ever a text key; what the program wrote is never one
        if (p.Lately && p.Phase == Speakers.Problem)
            parts.Add(new El(Tag.P, new T(p.Code is { } code && Speakers.Codes.Contains(code) ? "worker.code." + code : "worker.code.unknown")));
        if (away) parts.Add(new Muted(new Written((ref Html h, object? _) => h.T("worker.last", ("time", h.StampText(p.Seen!.Value))))));

        var actions = new List<IComponent>();
        if (canWrite && p.Lately && p.Phase == Speakers.Ready)
            actions.Add(new LinkButton("/chapters/new", p.HasChapters ? "worker.chapter.next" : "worker.chapter.first", ButtonKind.Primary) { IconName = Ic.Plus });
        actions.Add(new LinkButton($"/settings/connected-apps/{p.App}/revoke", "worker.revoke", ButtonKind.QuietDanger) { Dialog = true });
        parts.Add(new El(Tag.Div, [.. actions]).Class("cluster"));
        return new El(Tag.Div, [.. parts]).Class("stack");
    }

    // the same numbers and the same three steps as in the window of the program
    private static void Setup(List<IComponent> parts, SpeakingProgram p)
    {
        parts.Add(new Written((ref Html h, object? _) =>
        {
            const string none = "\u2013";
            new NumberStrip("worker.progress",
                new NumberBox(Ic.Download, p.Percent is { } percent ? Fmt.Percent(ref h, percent / 100.0) : none, "worker.tile.percent"),
                new NumberBox(Ic.Download, p.Speed is > 0 ? Fmt.Rate(ref h, p.Speed.Value) : none, "worker.tile.speed"),
                new NumberBox(Ic.Download, p.Left is { } left ? Left(ref h, left) : none, "worker.tile.left")).Write(ref h);
        }));
        if (p.Percent is { } whole) parts.Add(new Meter(whole, 100) { LabelKey = "worker.progress", Bare = true, MinPercent = 1 });
        parts.Add(new RowList([.. SetupProgress.Of(p.Parts, p.Step, p.Done, p.Total).Select(s => StepRow(s, p.Phase == Speakers.Paused))]));
    }

    // whole minutes, rounded up, so it never says "0"; from an hour on, hours and minutes
    private static string Left(ref Html h, long seconds)
    {
        var minutes = Math.Max(1, (seconds + 59) / 60);
        if (minutes < 60) return Fmt.Duration(ref h, TimeSpan.FromMinutes(minutes));
        var hours = Fmt.Duration(ref h, TimeSpan.FromHours(minutes / 60));
        return minutes % 60 == 0 ? hours : hours + " " + Fmt.Duration(ref h, TimeSpan.FromMinutes(minutes % 60));
    }

    private static IComponent StepRow(SetupStep step, bool paused)
    {
        var icon = step.State == StepState.Done ? Ic.Check : step.Name switch { "libraries" => Ic.Download, "install" => "cpu", _ => "headphones" };
        IComponent[] end = step.State switch
        {
            StepState.Now when !paused => [Badge.Info("worker.step.now")],
            StepState.Done => [Badge.Ok("worker.step.done")],
            _ => [],
        };
        IComponent? amount = step.Total is not > 0 ? null : new Written((ref Html h, object? _) =>
        {
            var (done, total, running) = (step.Done ?? 0, step.Total.Value, step.State == StepState.Now);
            if (step.Name == "install")
            {
                if (running) h.T("worker.of", ("done", Fmt.Number(ref h, done, 0)), ("total", Fmt.Number(ref h, total, 0)));
                else h.T("worker.parts", ("n", Fmt.Number(ref h, total, 0)));
            }
            else if (running) h.T("worker.of", ("done", Fmt.Bytes(ref h, done)), ("total", Fmt.Bytes(ref h, total)));
            else h.Text(Fmt.Bytes(ref h, total));
        });
        return new ListRow(new Lead(icon, step.State == StepState.Done ? "c" : null), new T("worker.step." + step.Name), amount, end);
    }

    private static void Speaking(List<IComponent> parts, SpokenChapter chapter)
    {
        // another person's chapter is not named: stories belong to their person
        IComponent name = chapter.Id is { } id ? new El(Tag.A, new Text(chapter.Title!)).Set(Attr.Href, "/chapters/" + id) : new T("worker.a_chapter");
        parts.Add(new El(Tag.P, new El(Tag.Strong, name)));
        // a first chapter often carries the name of its story: said once is enough
        if (chapter.Story is { } story && story != chapter.Title) parts.Add(new Muted(new Text(story)));
        parts.Add(new Meter(chapter.Done, chapter.Total) { LabelKey = "worker.progress_chapter", TextKey = chapter.Translating ? "worker.line" : "worker.sentence" });
    }

    private static Badge StateOf(SpeakingProgram p)
    {
        if (p.Seen is null) return Badge.Neutral("worker.connected");
        if (!p.Lately) return Badge.Gone("worker.unreachable");
        return p.Phase switch
        {
            null => Badge.Neutral("worker.connected"),
            Speakers.Setup => Badge.Wait("worker.setup"),
            Speakers.Working => Badge.Info("worker.working"),
            Speakers.Waiting => Badge.Wait("worker.waiting"),
            Speakers.Paused => Badge.Neutral("worker.paused"),
            Speakers.Problem => Badge.Danger("worker.problem"),
            _ => Badge.Ok("worker.ready"),
        };
    }
}

[Part("/parts/speakers", Words.WorkerPermission)]
public sealed class SpeakersPart(ReadSpeakers read, SpeakerProgram program) : Part
{
    private IReadOnlyList<SpeakingProgram> _programs = [];
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        var programs = await c.Run(read, default);
        if (!programs.Ok) { c.Fail(programs.Error!); return; }
        _programs = programs.Value;
        _canWrite = c.Allows(Words.WritePermission);
    }

    public override IComponent Define() => SpeakerList.Of(_programs, program.Carried, _canWrite);
}
