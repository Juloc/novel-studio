namespace NovelStudio.Speaker;

/// <summary>Beside the clock: open, pause, start with Windows, disconnect, quit. A normal Windows menu.</summary>
internal sealed class Tray : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _pause, _autostart, _disconnect;
    private readonly Texts _texts;

    public Tray(Texts texts, Icon icon, Action open, Action pause, Func<bool> autostart, Action<bool> setAutostart, Action disconnect, Action quit)
    {
        _texts = texts;
        var menu = new ContextMenuStrip();
        menu.Items.Add(texts.TrayOpen, null, (_, _) => open());
        _pause = new ToolStripMenuItem(texts.PauseButton, null, (_, _) => pause());
        _autostart = new ToolStripMenuItem(texts.TrayAutostart, null, (_, _) => setAutostart(!autostart()));
        _disconnect = new ToolStripMenuItem(texts.TrayDisconnect, null, (_, _) => disconnect());
        menu.Items.AddRange([_pause, new ToolStripSeparator(), _autostart, _disconnect, new ToolStripSeparator()]);
        menu.Items.Add(texts.TrayQuit, null, (_, _) => quit());
        menu.Opening += (_, _) => _autostart.Checked = autostart();
        _icon = new NotifyIcon { Icon = icon, Text = "Novel Studio", ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) open();
        };
    }

    public void Show(View view, bool connected, bool paused)
    {
        _pause.Text = paused ? _texts.ResumeButton : _texts.PauseButton;
        _pause.Enabled = connected && view.Kind is not (ViewKind.Start or ViewKind.Address or ViewKind.Browser);
        _disconnect.Enabled = connected;
        var text = "Novel Studio – " + view.Heading;
        _icon.Text = text.Length > 127 ? text[..127] : text;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
