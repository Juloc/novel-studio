using Base.Service;
using Base.Ui;
using Base.Web;
using Base.Web.Pages;
using Base.Web.Settings;

namespace NovelStudio;

/// <summary>
/// Who translates a chapter in another language: the program on the person's PC, or Claude. A settings area of its own, because a wide screen goes from the list of the settings straight to the first area.
/// Any signed-in person may change their own setting.
/// </summary>
[Page("/settings/translation", Permissions.Session, MaxBody = 4096)]
public sealed class TranslationPage(Studio.ReadTranslateWith read, SaveSettings save) : Page
{
    private const string Here = "/settings/translation";
    private string _way = Studio.Words.ByPc;

    public override async ValueTask Load(PageContext c)
    {
        var way = await c.Run(read, default);
        if (!way.Ok) { c.Fail(way.Error!); return; }
        _way = way.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var saved = await c.Run(save, new SaveSettingsInput([SettingChange.Text(Studio.Words.TranslateSetting, form.Get(Studio.Words.TranslateSetting))]));
        return saved.Ok ? PageResult.Redirect(Here, "settings.saved") : PageResult.From(saved.Error!);
    }

    public override void Define(PageBody page)
    {
        page.Title("translate.title").Back("/settings").Layout("narrow stack");
        page.Add(new Card(null, new Form(Here, new FormSelect(Studio.Words.TranslateSetting, "translate.setting", Form,
            [new Choice(Studio.Words.ByPc, "translate.setting_pc"), new Choice(Studio.Words.ByClaude, "translate.setting_claude")], _way))
        { Id = "translate-form", Autosave = true }));
    }
}
