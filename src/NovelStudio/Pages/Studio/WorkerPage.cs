using System.Globalization;
using Base.Core;
using Base.Ui;
using Base.Web.Settings;

namespace NovelStudio.Studio;

/// <summary>
/// The administrator's "Sprechprogramm": the program on the PC that makes the sound. Its key is made and taken back here (shown once), the page says whether it asked lately, and large AI jobs are
/// allowed here, since base has no field for that setting.
/// </summary>
[Page("/settings/worker", Words.WorkerPermission, MaxBody = 4096)]
public sealed class WorkerPage(ReadWorkerKey read, ReadInstallationSettings readSettings, MakeWorkerKey make, RevokeWorkerKey revoke, SaveInstallationSettings save) : Page
{
    private const string Here = "/settings/worker";
    private const int OrderCalls = 1000;

    private WorkerKeyState _key = new(null, null, false);
    private bool _allowed;
    private string? _made, _origin;

    public override async ValueTask Load(PageContext c)
    {
        _origin = c.Origin;
        var key = await c.Run(read, default);
        if (!key.Ok) { c.Fail(key.Error!); return; }
        _key = key.Value;
        var settings = await c.Run(readSettings, default);
        if (!settings.Ok) { c.Fail(settings.Error!); return; }
        _allowed = int.TryParse(settings.Value.GetValueOrDefault("ai.order_calls"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        switch (form.Get("do"))
        {
            case "make":
                var made = await c.Run(make, default);
                if (!made.Ok) return PageResult.From(made.Error!);
                _made = made.Value;
                await Load(c);
                return PageResult.Render();                        // the only time the key is shown: nothing is kept for a later request
            case "revoke":
                var revoked = await c.Run(revoke, default);
                return revoked.Ok ? PageResult.Redirect(Here, "hint.key_revoked") : PageResult.From(revoked.Error!);
            default:
                var on = form.Get("allow") == "1";
                var change = on ? new SettingChange("ai.order_calls", OrderCalls.ToString(CultureInfo.InvariantCulture)) : SettingChange.Reset("ai.order_calls");
                var saved = await c.Run(save, new SaveSettingsInput([change]));
                return saved.Ok ? PageResult.Redirect(Here, on ? "hint.orders_on" : "hint.orders_off") : PageResult.From(saved.Error!);
        }
    }

    public override void Define(PageBody page)
    {
        page.Title("worker.title").Back("/settings").Layout("narrow stack");
        var card = new List<IComponent> { new Muted("worker.intro") };
        if (_made is { } key)
        {
            // one line to copy each
            card.Add(Notice.Warn("worker.once"));
            card.Add(new CopyText("$env:NOVEL_STUDIO_URL = \"" + _origin + "\"", "worker.copy"));
            card.Add(new CopyText("$env:NOVEL_STUDIO_KEY = \"" + key + "\"", "worker.copy"));
            card.Add(new El(Tag.P, new T("worker.then")));
            card.Add(new CopyText("python worker/main.py", "worker.copy"));
        }
        card.Add(new El(Tag.Div, _key.Made is null ? Badge.Neutral("worker.no_key") : _key.Lately ? Badge.Ok("worker.seen_lately") : Badge.Wait("worker.not_seen")).Class("cluster"));
        if (_key.Seen is { } seen) card.Add(new Muted(new Written((ref Html h, object? _) => h.T("worker.last", ("time", h.StampText(seen))))));
        var buttons = new List<IComponent> { new PostButton(Here, _key.Made is null ? "worker.make" : "worker.make_new") { Kind = ButtonKind.Primary, Mini = false, IconName = "key", Fields = [("do", "make")], Confirms = MakeWorkerKey.Purpose } };
        if (_key.Made is not null) buttons.Add(new PostButton(Here, "worker.revoke") { Kind = ButtonKind.QuietDanger, Mini = false, IconName = Ic.Trash, Fields = [("do", "revoke")], Confirms = MakeWorkerKey.Purpose });
        card.Add(new El(Tag.Div, [.. buttons]).Class("cluster"));
        page.Add(new Card("worker.title", new El(Tag.Div, [.. card]).Class("stack")));
        page.Add(new Card("worker.orders", new Form(Here,
            new HiddenField("do", "orders"),
            new FormSwitch("allow", "worker.orders_switch", Form, _allowed, "worker.orders_hint"),
            new El(Tag.Div, Button.Primary("common.save", Ic.Check)).Class("cluster"))));
    }
}
