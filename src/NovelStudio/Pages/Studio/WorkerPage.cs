using System.Globalization;
using Base.Core;
using Base.Ui;
using Base.Web.Settings;

namespace NovelStudio.Studio;

/// <summary>
/// The administrator's "Sprechprogramm": the connected programs on PCs and what they last said, and whether large AI jobs are allowed, since base has no field for that setting.
/// </summary>
[Page("/settings/worker", Words.WorkerPermission, MaxBody = 4096)]
public sealed class WorkerPage(ReadSpeakers read, ReadInstallationSettings readSettings, SaveInstallationSettings save) : Page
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
        var card = new List<IComponent> { new Muted("worker.intro") };
        foreach (var program in _programs) card.Add(new El(Tag.P, new Text(program.Name)));
        page.Add(new Card("worker.title", new El(Tag.Div, [.. card]).Class("stack")));
        page.Add(new Card("worker.orders", new Form(Here,
            new HiddenField("do", "orders"),
            new FormSwitch("allow", "worker.orders_switch", Form, _allowed, "worker.orders_hint"),
            new El(Tag.Div, Button.Primary("common.save", Ic.Check)).Class("cluster"))));
    }
}
