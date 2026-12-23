namespace NovelStudio.Speaker;

/// <summary>The small window: it only draws a <see cref="View"/> and tells when the one button is pressed.</summary>
internal sealed class MainWindow : Form
{
    private const int Wide = 400, High = 300, Edge = 32, Gap = 12;

    private readonly Tile _tile = new();
    private readonly Words _heading = new(), _sentence = new();
    private readonly TextBox _address = new() { BorderStyle = BorderStyle.None, TextAlign = HorizontalAlignment.Center };
    private readonly Panel _field = new();
    private readonly Bar _bar = new();
    private readonly RoundButton _button = new();
    private readonly Texts _texts;
    private readonly List<Font> _fonts = [];
    private View _view;
    private Palette _colors = Palette.Of(false);

    public MainWindow(Texts texts, Icon icon)
    {
        _texts = texts;
        _view = View.Of(texts, ViewKind.Starting);
        Text = "Novel Studio";
        Icon = icon;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        _address.AccessibleName = texts.AddressLabel;
        _field.Controls.Add(_address);
        _field.Paint += (_, e) =>
        {
            using var pen = new Pen(_address.Focused ? Palette.Fill : _colors.FieldLine, Scaling * (_address.Focused ? 2 : 1));
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = Draw.Round(new RectangleF(1, 1, _field.Width - 3, _field.Height - 3), 8 * Scaling);
            e.Graphics.DrawPath(pen, path);
        };
        _address.GotFocus += (_, _) => _field.Invalidate();
        _address.LostFocus += (_, _) => _field.Invalidate();
        _tile.TabIndex = 0;
        _field.TabIndex = 1;
        _button.TabIndex = 2;
        _button.Click += (_, _) => Pressed?.Invoke(_address.Text);
        Controls.AddRange([_tile, _heading, _sentence, _field, _bar, _button]);
        AcceptButton = _button;
        Theme(Native.SystemIsDark());
        Show(_view);
    }

    public event Action<string>? Pressed;

    /// <summary>A scale for a picture; else the one of the screen.</summary>
    public float? ForcedScale { get; init; }

    private float Scaling => ForcedScale ?? DeviceDpi / 96f;

    private int Px(float logical) => (int)Math.Round(logical * Scaling);

    public void Show(View view)
    {
        var changed = view.Heading != _view.Heading;
        var asked = view.AsksAddress && !_field.Visible;
        _view = view;
        _tile.Glyph = view.Glyph;
        _tile.AccessibleName = view.Heading;
        _heading.Text = view.Heading;
        _sentence.Text = view.Sentence;
        _button.Text = view.Button;
        _button.AccessibleName = view.Button;
        _bar.AccessibleName = view.Progress is >= 0 ? $"{Texts.Percent(view.Progress.Value)} %" : view.Heading;
        Arrange();
        if (asked) _address.Focus();
        if (changed && IsHandleCreated)
        {
            _heading.AccessibilityObject.RaiseLiveRegionChanged();
            _sentence.AccessibilityObject.RaiseLiveRegionChanged();
        }
    }

    public void Theme(bool dark)
    {
        _colors = Palette.Of(dark);
        BackColor = _colors.Window;
        foreach (var control in new Control[] { _tile, _heading, _sentence, _field, _bar, _button }) control.BackColor = _colors.Window;
        _heading.ForeColor = _colors.Text;
        _sentence.ForeColor = _colors.Muted;
        _address.BackColor = _colors.Window;
        _address.ForeColor = _colors.Text;
        _bar.Track = _colors.Track;
        _button.Ring = _colors.Text;
        if (IsHandleCreated)
        {
            var on = dark ? 1 : 0;
            _ = Native.DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int));       // the title bar as well
        }
        _dark = dark;
        Invalidate(true);
    }

    private bool _dark;

    private Font Font_(string family, float size)
    {
        var font = new Font(family, size * Scaling, GraphicsUnit.Pixel);
        _fonts.Add(font);
        return font;
    }

    private float _fontsFor;

    private void Arrange()
    {
        if (_fontsFor != Scaling)
        {
            _fontsFor = Scaling;
            _heading.Font = Font_("Segoe UI Semibold", 18);
            _sentence.Font = Font_("Segoe UI", 14);
            _button.Font = Font_("Segoe UI Semibold", 14);
            _address.Font = Font_("Segoe UI", 14);
            ClientSize = new Size(Px(Wide), Px(High));
        }
        _heading.LineHeight = 24 * Scaling;
        _sentence.LineHeight = 21 * Scaling;
        _button.Scaling = Scaling;

        var inner = Px(Wide - 2 * Edge);
        var heading = Px(24) * _heading.Lines(inner).Count;
        var sentence = Px(21) * _sentence.Lines(inner).Count;
        // the bar keeps its place when there is no progress; the address field stands there when asked for
        var middle = _view.AsksAddress ? Px(36) : Px(6);
        var total = Px(64) + Px(Gap) + heading + Px(Gap) + sentence + Px(Gap) + middle + Px(Gap) + Px(36);
        var y = Math.Max(Px(12), (Px(High) - total) / 2);
        _tile.SetBounds((Px(Wide) - Px(64)) / 2, y, Px(64), Px(64));
        y += Px(64) + Px(Gap);
        _heading.SetBounds(Px(Edge), y, inner, heading);
        y += heading + Px(Gap);
        _sentence.SetBounds(Px(Edge), y, inner, sentence);
        y += sentence + Px(Gap);
        _field.Visible = _view.AsksAddress;
        _field.SetBounds(Px(Edge), y, inner, Px(36));
        _address.SetBounds(Px(10), (Px(36) - _address.PreferredHeight) / 2, inner - Px(20), _address.PreferredHeight);
        _bar.Visible = !_view.AsksAddress && _view.Progress is not null;
        _bar.SetBounds(Px(Edge), y, inner, Px(6));
        _bar.Value = _view.Progress ?? 0;
        y += middle + Px(Gap);
        // as wide as its words, with room; the ring of the focus needs 4 around it
        var width = Math.Min(inner, TextRenderer.MeasureText(_button.Text, _button.Font).Width + Px(40));
        _button.SetBounds((Px(Wide) - width) / 2 - Px(4), y - Px(4), width + Px(8), Px(36) + Px(8));
        _button.Invalidate();
    }

    /// <summary>For a picture: the focus ring shown.</summary>
    public void ShowRing() => _button.AlwaysRing = true;

    public void TypeAddress(string text)
    {
        _address.Text = text;
        _address.Select(text.Length, 0);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme(_dark);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Arrange();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) Hide();
        base.OnKeyDown(e);
    }

    // closing the window keeps the program running beside the clock
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var font in _fonts) font.Dispose();
        base.Dispose(disposing);
    }
}
