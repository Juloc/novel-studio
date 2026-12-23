using System.Globalization;
using Base.Core;
using Base.Ui;
using Base.Web.Settings;

namespace NovelStudio.Studio;

/// <summary>
/// The administrator's "Sprechprogramm": the download of the program for the PC (while none is connected, with the three steps), then each connected program with what it last said, and whether large AI jobs are allowed, since base has
/// no field for that setting.
/// </summary>
[Page("/settings/worker", Words.WorkerPermission, MaxBody = 4096)]
public sealed class WorkerPage(ReadSpeakers read, ReadInstallationSettings readSettings, SaveInstallationSettings save, SpeakerProgram program) : Page
{
    private const string Here = "/settings/worker";
    private const int OrderCalls = 1000;

    private IReadOnlyList<SpeakingProgram> _programs = [];
    private bool _allowed;

    public override async ValueTask Load(PageContext c)
    {
        var programs = await c.Run(read, default);
        if (!programs.Ok) { c.Fail(programs.Error!); return; }
        _programs = programs.Value;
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
        page.Add(new Card("worker.title", new LiveRegion(Speakers.Region, "/parts/speakers", "/api/live/speakers", SpeakerList.Of(_programs, program.Carried))));
        page.Add(new Card("worker.orders", new Form(Here,
            new HiddenField("do", "orders"),
            new FormSwitch("allow", "worker.orders_switch", Form, _allowed, "worker.orders_hint"),
            new El(Tag.Div, Button.Primary("common.save", Ic.Check)).Class("cluster"))));
    }
}

/// <summary>What the card of the speaking program shows: the download while no program is connected, else the programs. The page writes it, and its part again when a program says something new.</summary>
internal static class SpeakerList
{
    public static El Of(IReadOnlyList<SpeakingProgram> programs, bool carried) =>
        new El(Tag.Div, [.. programs.Count == 0 ? Start(carried) : Connected(programs, carried)]).Class("stack");

    private static List<IComponent> Start(bool carried)
    {
        var parts = new List<IComponent> { new Muted("worker.intro") };
        if (!carried) { parts.Add(Notice.Warn("worker.no_program")); return parts; }
        parts.Add(new El(Tag.Div, new LinkButton(ProgramRoutes.Download, "worker.download", ButtonKind.Primary) { IconName = Ic.Download }).Class("cluster"));
        parts.Add(new El(Tag.Div, new El(Tag.P, new T("worker.step1")), new El(Tag.P, new T("worker.step2")), new El(Tag.P, new T("worker.step3"))));
        parts.Add(new Muted("worker.unsigned"));
        return parts;
    }

    private static List<IComponent> Connected(IReadOnlyList<SpeakingProgram> programs, bool carried)
    {
        var parts = new List<IComponent>();
        foreach (var p in programs) parts.Add(Row(p));
        parts.Add(carried
            ? new El(Tag.Div, new LinkButton(ProgramRoutes.Download, "worker.download", ButtonKind.Quiet) { IconName = Ic.Download }).Class("cluster")
            : new Muted("worker.no_program"));
        return parts;
    }

    private static El Row(SpeakingProgram p)
    {
        var parts = new List<IComponent> { new El(Tag.P, new El(Tag.Strong, new Text(p.Name))), new El(Tag.Div, StateOf(p)).Class("cluster") };
        // only the known words are ever a text key; what the program wrote is never one
        if (p.Lately && p.Phase == Speakers.Problem)
            parts.Add(new El(Tag.P, new T(p.Code is { } code && Speakers.Codes.Contains(code) ? "worker.code." + code : "worker.code.unknown")));
        if (p.Seen is { } seen) parts.Add(new Muted(new Written((ref Html h, object? _) => h.T("worker.last", ("time", h.StampText(seen))))));
        parts.Add(new El(Tag.Div, new LinkButton($"/settings/connected-apps/{p.App}/revoke", "worker.revoke", ButtonKind.QuietDanger) { Mini = true, Dialog = true }).Class("cluster"));
        return new El(Tag.Div, [.. parts]).Class("stack");
    }

    private static Badge StateOf(SpeakingProgram p)
    {
        if (p.Seen is null) return Badge.Neutral("worker.connected");
        if (!p.Lately) return Badge.Gone("worker.unreachable");
        return p.Phase switch
        {
            Speakers.Setup => Setup(p),
            Speakers.Working => Badge.Info("worker.working"),
            Speakers.Waiting => Badge.Wait("worker.waiting"),
            Speakers.Problem => Badge.Danger("worker.problem"),
            _ => Badge.Ok("worker.ready"),
        };
    }

    private static Badge Setup(SpeakingProgram p)
    {
        var key = p.Step is { } step && Speakers.Steps.Contains(step) ? "worker.setup." + step : "worker.setup";
        int? percent = p is { Done: { } done, Total: > 0 and { } total } ? (int)Math.Clamp(done * 100.0 / total, 0, 100) : null;
        return Badge.Of(new Written((ref Html h, object? _) =>
        {
            h.T(key);
            if (percent is { } n) { h.Text(" · "); h.T("worker.percent", ("percent", n.ToString(CultureInfo.InvariantCulture))); }
        }), BadgeKind.Wait);
    }
}

[Part("/parts/speakers", Words.WorkerPermission)]
public sealed class SpeakersPart(ReadSpeakers read, SpeakerProgram program) : Part
{
    private IReadOnlyList<SpeakingProgram> _programs = [];

    public override async ValueTask Load(PageContext c)
    {
        var programs = await c.Run(read, default);
        if (!programs.Ok) { c.Fail(programs.Error!); return; }
        _programs = programs.Value;
    }

    public override IComponent Define() => SpeakerList.Of(_programs, program.Carried);
}
