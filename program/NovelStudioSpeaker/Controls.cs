using System.Drawing.Drawing2D;

namespace NovelStudio.Speaker;

/// <summary>The sign above the heading. It says nothing that the heading does not.</summary>
internal sealed class Tile : Control
{
    private Glyph _glyph;

    public Tile()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        AccessibleRole = AccessibleRole.Graphic;
    }

    public Glyph Glyph
    {
        get => _glyph;
        set { _glyph = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e) => Draw.Tile(e.Graphics, new RectangleF(0, 0, Width, Height), _glyph);
}

/// <summary>A centred text of several lines with its own line height; a screen reader reads it as any label and is told when it changes.</summary>
internal sealed class Words : Label
{
    public float LineHeight { get; set; }

    public Words()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoSize = false;
        LiveSetting = System.Windows.Forms.Automation.AutomationLiveSetting.Polite;
    }

    public List<string> Lines(int width)
    {
        using var g = CreateGraphics();
        var lines = new List<string>();
        var line = "";
        foreach (var word in Text.Split(' '))
        {
            var longer = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && TextRenderer.MeasureText(g, longer, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width > width)
            {
                lines.Add(line);
                line = word;
            }
            else line = longer;
        }
        lines.Add(line);
        return lines;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using var back = new SolidBrush(BackColor);
        e.Graphics.FillRectangle(back, ClientRectangle);
        var y = 0f;
        foreach (var line in Lines(Width))
        {
            TextRenderer.DrawText(e.Graphics, line, Font, new Rectangle(0, (int)y, Width, (int)Math.Ceiling(LineHeight)), ForeColor, BackColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            y += LineHeight;
        }
    }
}

/// <summary>The bar: a share, or a piece that moves when nothing says how far it is.</summary>
internal sealed class Bar : Control
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 40 };
    private double _value;
    private float _at = 0.3f;

    public Bar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        AccessibleRole = AccessibleRole.ProgressBar;
        _timer.Tick += (_, _) =>
        {
            _at = (_at + 0.012f) % 1.3f;
            Invalidate();
        };
    }

    public Color Track { get; set; }

    /// <summary>0 to 1, or below 0 for a moving piece.</summary>
    public double Value
    {
        get => _value;
        set
        {
            _value = value;
            _timer.Enabled = value < 0 && Visible;
            Invalidate();
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        _timer.Enabled = _value < 0 && Visible;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        using var back = new SolidBrush(BackColor);
        g.FillRectangle(back, ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        Draw.Fill(g, new RectangleF(0, 0, Width, Height), Height / 2f, Track);
        var part = _value >= 0
            ? new RectangleF(0, 0, _value <= 0 ? 0 : Math.Max(Height, (float)(Width * Math.Min(1, _value))), Height)
            : RectangleF.Intersect(new RectangleF((_at - 0.3f) * Width, 0, 0.3f * Width, Height), new RectangleF(0, 0, Width, Height));
        Draw.Fill(g, part, Height / 2f, Palette.Fill);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>The one button: a real button for keyboard and screen reader, painted rounded.</summary>
internal sealed class RoundButton : Button
{
    private bool _over;

    public RoundButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
    }

    public float Scaling { get; set; } = 1;
    public Color Ring { get; set; }
    /// <summary>For a picture of the focused state.</summary>
    public bool AlwaysRing { get; set; }

    protected override void OnMouseEnter(EventArgs e) { _over = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { _over = false; base.OnMouseLeave(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        using var back = new SolidBrush(BackColor);
        g.FillRectangle(back, ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        // room around the button for the ring of the focus
        var gap = 4 * Scaling;
        var body = new RectangleF(gap, gap, Width - 2 * gap, Height - 2 * gap);
        Draw.Fill(g, body, 8 * Scaling, _over ? Palette.ButtonOver : Palette.Button);
        if (AlwaysRing || (Focused && ShowFocusCues))
        {
            using var pen = new Pen(Ring, 2 * Scaling);
            using var path = Draw.Round(RectangleF.Inflate(body, 2.5f * Scaling, 2.5f * Scaling), 10 * Scaling);
            g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, Text, Font, Rectangle.Round(body), Palette.ButtonText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }
}
