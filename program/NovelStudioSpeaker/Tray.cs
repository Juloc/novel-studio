using Avalonia.Controls;

namespace NovelStudio.Speaker;

/// <summary>Beside the clock: what is being done, and open, pause, speak next, start with Windows, disconnect, quit (docs/PROGRAM.md).</summary>
internal sealed class Tray : IDisposable
{
    private readonly TrayIcon _icon;
    private readonly NativeMenuItem _head, _pause, _next, _autostart, _disconnect;
    private readonly Action<Guid> _speakNext;
    private IReadOnlyList<TrayChapter> _chapters = [];
    private TrayPicture? _picture;

    public Tray(App app, Texts texts, Action open, Action pause, Action<Guid> speakNext, Func<bool> autostart, Action<bool> setAutostart, Action disconnect, Action quit)
    {
        _speakNext = speakNext;
        NativeMenuItem Item(string header, Action act)
        {
            var item = new NativeMenuItem(header);
            item.Click += (_, _) => act();
            return item;
        }
        _head = new NativeMenuItem("Novel Studio") { IsEnabled = false };
        _pause = Item(texts.PauseButton, pause);
        _next = new NativeMenuItem(texts.SpeakNext) { Menu = new NativeMenu(), IsEnabled = false };
        _disconnect = Item(texts.TrayDisconnect, disconnect);
        _autostart = new NativeMenuItem(texts.TrayAutostart) { ToggleType = MenuItemToggleType.CheckBox, IsChecked = autostart() };
        _autostart.Click += (_, _) =>
        {
            setAutostart(!autostart());
            _autostart.IsChecked = autostart();
        };
        var menu = new NativeMenu();
        foreach (var item in new NativeMenuItemBase[] { _head, new NativeMenuItemSeparator(), Item(texts.TrayOpen, open), _pause, _next, new NativeMenuItemSeparator(), _autostart, _disconnect, Item(texts.TrayQuit, quit) })
            menu.Add(item);
        menu.NeedsUpdate += (_, _) => _autostart.IsChecked = autostart();
        _icon = new TrayIcon { ToolTipText = "Novel Studio", Menu = menu };
        Picture(new TrayPicture(TrayState.Idle, 0, TrayArt.Size()));
        _icon.Clicked += (_, _) => open();
        TrayIcon.SetIcons(app, [_icon]);
    }

    public void Show(TrayView view)
    {
        _head.Header = Escape(view.Head);
        _pause.Header = view.Pause;
        _pause.IsEnabled = view.CanPause;
        _disconnect.IsEnabled = view.CanDisconnect;
        _next.IsEnabled = view.Next.Count > 0;
        if (!_chapters.SequenceEqual(view.Next))
        {
            _chapters = view.Next;
            var items = _next.Menu!.Items;
            items.Clear();
            foreach (var chapter in view.Next)
            {
                var item = new NativeMenuItem(Escape(chapter.Label));
                item.Click += (_, _) => _speakNext(chapter.Id);
                items.Add(item);
            }
        }
        if (_icon.ToolTipText != view.Tooltip) _icon.ToolTipText = view.Tooltip;
        Picture(new TrayPicture(view.State, view.Percent, TrayArt.Size()));
    }

    // a single underline would be taken for the mark of an access key
    private static string Escape(string text) => text.Replace("_", "__", StringComparison.Ordinal);

    // drawn again only when something in it changes
    private void Picture(TrayPicture picture)
    {
        if (picture == _picture) return;
        _picture = picture;
        using var drawn = TrayArt.Draw(picture);
        _icon.Icon = new WindowIcon(drawn);
    }

    public void Dispose()
    {
        _icon.IsVisible = false;
        _icon.Dispose();
    }
}
