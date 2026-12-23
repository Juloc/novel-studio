using Base.Service;
using Base.Ui;
using Base.Web;
using Base.Web.Pages;
using Base.Web.Settings;

namespace NovelStudio;

/// <summary>
/// The settings: the list of areas (on a phone; a wide screen goes to the first area), who translates a chapter in another language, and the person's own switch for the AI (<see cref="AiCard"/>, which posts
/// to the base's address and leads back here). Any signed-in person may change their own settings, whatever the role.
/// </summary>
[Page("/settings", Permissions.Session, MaxBody = 4096)]
public sealed class SettingsPage(ReadAiState readAi, Studio.ReadTranslateWith readTranslate, SaveSettings save) : Page
{
    private AiState _ai = new(false, false, 0, 0);
    private string _translate = Studio.Words.ByPc;

    public override async ValueTask Load(PageContext c)
    {
        var ai = await c.Run(readAi, default);
        if (!ai.Ok) { c.Fail(ai.Error!); return; }
        _ai = ai.Value;
        var translate = await c.Run(readTranslate, default);
        if (!translate.Ok) { c.Fail(translate.Error!); return; }
        _translate = translate.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var saved = await c.Run(save, new SaveSettingsInput([SettingChange.Text(Studio.Words.TranslateSetting, form.Get(Studio.Words.TranslateSetting))]));
        return saved.Ok ? PageResult.Redirect("/settings", "settings.saved") : PageResult.From(saved.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("settings.title").Layout("narrow stack");
        // a phone has no side menu: the areas are a list first (decision 422)
        page.Add(new SettingsAreas());
        page.Add(new Card(null, new Form("/settings", new FormSelect(Studio.Words.TranslateSetting, "translate.setting", Form,
            [new Choice(Studio.Words.ByPc, "translate.setting_pc"), new Choice(Studio.Words.ByClaude, "translate.setting_claude")], _translate))
        { Id = "translate-form", Autosave = true }));
        page.Add(new AiCard(Form, _ai, "/settings"));
    }
}
