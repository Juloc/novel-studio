using System.Drawing.Drawing2D;

namespace NovelStudio.Speaker;

internal sealed record Palette(Color Window, Color Text, Color Muted, Color Track, Color Field, Color FieldLine)
{
    public static readonly Color Tile = Color.FromArgb(0xFA, 0xEE, 0xDA), Sign = Color.FromArgb(0x85, 0x4F, 0x0B), Fill = Color.FromArgb(0xEF, 0x9F, 0x27),
        Button = Color.FromArgb(0xFA, 0xC7, 0x75), ButtonOver = Color.FromArgb(0xF6, 0xBB, 0x5B), ButtonText = Color.FromArgb(0x41, 0x24, 0x02);

    public static Palette Of(bool dark) => dark
        ? new(Color.FromArgb(0x2B, 0x2B, 0x2B), Color.FromArgb(0xF5, 0xF5, 0xF4), Color.FromArgb(0xB4, 0xB2, 0xA9), Color.FromArgb(0x45, 0x45, 0x45), Color.FromArgb(0x1F, 0x1F, 0x1F), Color.FromArgb(0x5A, 0x5A, 0x5A))
        : new(Color.White, Color.FromArgb(0x1A, 0x1A, 0x1A), Color.FromArgb(0x5F, 0x5E, 0x5A), Color.FromArgb(0xE8, 0xE7, 0xE3), Color.White, Color.FromArgb(0xC9, 0xC7, 0xC0));
}

/// <summary>Rounded shapes and the line drawings, drawn smooth at any scale.</summary>
internal static class Draw
{
    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void Fill(Graphics g, RectangleF r, float radius, Color color)
    {
        if (r.Width <= 0) return;
        using var path = Round(r, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    /// <summary>The square of 64 with the sign of 24 in its middle.</summary>
    public static void Tile(Graphics g, RectangleF at, Glyph glyph)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var unit = at.Width / 64;
        Fill(g, at, 16 * unit, Palette.Tile);
        var state = g.Save();
        // the sign is drawn on a grid of 24, a little larger than it
        g.TranslateTransform(at.X + 16 * unit, at.Y + 16 * unit);
        g.ScaleTransform(32 * unit / 24, 32 * unit / 24);
        using var pen = new Pen(Palette.Sign, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        Sign(g, pen, glyph);
        g.Restore(state);
    }

    private static void Sign(Graphics g, Pen pen, Glyph glyph)
    {
        void Line(float x1, float y1, float x2, float y2) => g.DrawLine(pen, x1, y1, x2, y2);
        void Box(float x, float y, float w, float h, float r)
        {
            using var path = Round(new RectangleF(x, y, w, h), r);
            g.DrawPath(pen, path);
        }
        switch (glyph)
        {
            case Glyph.Headphones:
                g.DrawArc(pen, 4, 4, 16, 16, 180, 180);
                Line(4, 12, 4, 15);
                Line(20, 12, 20, 15);
                Box(3, 13.5f, 4.5f, 6.5f, 2);
                Box(16.5f, 13.5f, 4.5f, 6.5f, 2);
                break;
            case Glyph.Download:
                Line(12, 4, 12, 15);
                g.DrawLines(pen, [new PointF(7, 10.5f), new(12, 15.5f), new(17, 10.5f)]);
                Line(5, 20, 19, 20);
                break;
            case Glyph.Check:
                g.DrawLines(pen, [new PointF(5, 12.5f), new(10, 17.5f), new(19, 7.5f)]);
                break;
            case Glyph.Microphone:
                Box(9, 3, 6, 11, 3);
                g.DrawArc(pen, 5.5f, 5, 13, 12.5f, 0, 180);
                Line(12, 17.5f, 12, 21);
                Line(8.5f, 21, 15.5f, 21);
                break;
            case Glyph.Link:
                Box(3, 5, 18, 14, 2.5f);
                Line(3, 9.5f, 21, 9.5f);
                Line(6, 7.2f, 6.2f, 7.2f);
                Line(8.8f, 7.2f, 9, 7.2f);
                break;
            case Glyph.Globe:
                g.DrawEllipse(pen, 3.5f, 3.5f, 17, 17);
                g.DrawEllipse(pen, 8, 3.5f, 8, 17);
                Line(3.5f, 12, 20.5f, 12);
                break;
            case Glyph.Pause:
                Line(9, 6, 9, 18);
                Line(15, 6, 15, 18);
                break;
            case Glyph.Clock:
                g.DrawEllipse(pen, 3.5f, 3.5f, 17, 17);
                g.DrawLines(pen, [new PointF(12, 7.5f), new(12, 12), new(15.5f, 14)]);
                break;
            case Glyph.CloudOff:
                using (var cloud = new GraphicsPath())
                {
                    cloud.AddArc(3, 10, 8, 8, 90, 180);
                    cloud.AddArc(7, 6, 10, 10, 190, 140);
                    cloud.AddArc(13, 10, 8, 8, 270, 180);
                    cloud.CloseFigure();
                    g.DrawPath(pen, cloud);
                }
                Line(4, 4, 20, 20);
                break;
            default:
                g.DrawPolygon(pen, [new PointF(12, 4), new(21, 19.5f), new(3, 19.5f)]);
                Line(12, 10, 12, 14);
                Line(12, 17, 12, 17.1f);
                break;
        }
    }

    public static Icon TrayIcon(int size)
    {
        using var bitmap = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Fill(g, new RectangleF(0, 0, size, size), size / 4f, Palette.Tile);
            g.ScaleTransform(size / 24f, size / 24f);
            using var pen = new Pen(Palette.Sign, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            Sign(g, pen, Glyph.Headphones);
        }
        var handle = bitmap.GetHicon();
        var icon = (Icon)Icon.FromHandle(handle).Clone();
        Native.DestroyIcon(handle);
        return icon;
    }
}
