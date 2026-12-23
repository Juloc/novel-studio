using Avalonia.Controls;

namespace NovelStudio.Speaker;

/// <summary>Beside the clock: open, pause, start with Windows, disconnect, quit.</summary>
internal sealed class Tray : IDisposable
{
    private readonly TrayIcon _icon;
    private readonly NativeMenuItem _pause, _autostart, _disconnect;
    private readonly Texts _texts;

    public Tray(App app, Texts texts, Action open, Action pause, Func<bool> autostart, Action<bool> setAutostart, Action disconnect, Action quit)
    {
        _texts = texts;
        NativeMenuItem Item(string header, Action act)
        {
            var item = new NativeMenuItem(header);
            item.Click += (_, _) => act();
            return item;
        }
        _pause = Item(texts.PauseButton, pause);
        _disconnect = Item(texts.TrayDisconnect, disconnect);
        _autostart = new NativeMenuItem(texts.TrayAutostart) { ToggleType = MenuItemToggleType.CheckBox, IsChecked = autostart() };
        _autostart.Click += (_, _) =>
        {
            setAutostart(!autostart());
            _autostart.IsChecked = autostart();
        };
        var menu = new NativeMenu();
        foreach (var item in new NativeMenuItemBase[] { Item(texts.TrayOpen, open), _pause, new NativeMenuItemSeparator(), _autostart, _disconnect, new NativeMenuItemSeparator(), Item(texts.TrayQuit, quit) })
            menu.Add(item);
        menu.NeedsUpdate += (_, _) => _autostart.IsChecked = autostart();
        using (var icon = typeof(Tray).Assembly.GetManifestResourceStream("app.ico")!)
            _icon = new TrayIcon { Icon = new WindowIcon(icon), ToolTipText = "Novel Studio", Menu = menu };
        _icon.Clicked += (_, _) => open();
        TrayIcon.SetIcons(app, [_icon]);
    }

    public void Show(View view, bool connected, bool paused)
    {
        _pause.Header = paused ? _texts.ResumeButton : _texts.PauseButton;
        _pause.IsEnabled = connected && view.Kind is not (ViewKind.Start or ViewKind.Address or ViewKind.Browser);
        _disconnect.IsEnabled = connected;
        var text = "Novel Studio – " + view.Heading;
        _icon.ToolTipText = text.Length > 127 ? text[..127] : text;
    }

    public void Dispose()
    {
        _icon.IsVisible = false;
        _icon.Dispose();
    }
}
