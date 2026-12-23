using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace NovelStudio.Speaker;

/// <summary>Avalonia's application: the Fluent theme, light and dark after Windows.</summary>
internal sealed class App(Action<App> ready) : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Default;
        Name = "Novel Studio";
    }

    public override void OnFrameworkInitializationCompleted()
    {
        ready(this);
        base.OnFrameworkInitializationCompleted();
    }

    public void Quit(int code = 0)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown(code);
    }
}
