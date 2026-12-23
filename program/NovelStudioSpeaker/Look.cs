using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace NovelStudio.Speaker;

internal sealed record Palette(Color Window, Color Text, Color Muted, Color Track, Color FieldLine)
{
    public static readonly Color Tile = Color.FromRgb(0xFA, 0xEE, 0xDA), Sign = Color.FromRgb(0x85, 0x4F, 0x0B), Fill = Color.FromRgb(0xEF, 0x9F, 0x27),
        Button = Color.FromRgb(0xFA, 0xC7, 0x75), ButtonOver = Color.FromRgb(0xF6, 0xBB, 0x5B), ButtonText = Color.FromRgb(0x41, 0x24, 0x02);

    public static Palette Of(bool dark) => dark
        ? new(Color.FromRgb(0x2B, 0x2B, 0x2B), Color.FromRgb(0xF5, 0xF5, 0xF4), Color.FromRgb(0xB4, 0xB2, 0xA9), Color.FromRgb(0x45, 0x45, 0x45), Color.FromRgb(0x5A, 0x5A, 0x5A))
        : new(Colors.White, Color.FromRgb(0x1A, 0x1A, 0x1A), Color.FromRgb(0x5F, 0x5E, 0x5A), Color.FromRgb(0xE8, 0xE7, 0xE3), Color.FromRgb(0xC9, 0xC7, 0xC0));
}

/// <summary>The square of 64 with a line drawing of 24 to 32 in its middle. It says nothing that the heading does not.</summary>
internal sealed class Tile : Control
{
    private Glyph _glyph;

    public Tile()
    {
        Width = Height = 64;
        Avalonia.Automation.AutomationProperties.SetAccessibilityView(this, Avalonia.Automation.AccessibilityView.Raw);
    }

    public Glyph Glyph
    {
        get => _glyph;
        set
        {
            _glyph = value;
            InvalidateVisual();
        }
    }

    // drawn on a grid of 24
    private static string Path_(Glyph glyph) => glyph switch
    {
        Glyph.Headphones => "M4,15 L4,12 A8,8 0 0 1 20,12 L20,15 M5,13.5 A2,2 0 0 1 7.5,15.5 L7.5,18 A2,2 0 0 1 5,20 A2,2 0 0 1 3,18 L3,15.5 A2,2 0 0 1 5,13.5 Z M19,13.5 A2,2 0 0 1 21,15.5 L21,18 A2,2 0 0 1 19,20 A2,2 0 0 1 16.5,18 L16.5,15.5 A2,2 0 0 1 19,13.5 Z",
        Glyph.Download => "M12,4 L12,15 M7,10.5 L12,15.5 L17,10.5 M5,20 L19,20",
        Glyph.Check => "M5,12.5 L10,17.5 L19,7.5",
        Glyph.Microphone => "M9,6 A3,3 0 0 1 15,6 L15,11 A3,3 0 0 1 9,11 Z M5.5,11 A6.5,6.5 0 0 0 18.5,11 M12,17.5 L12,21 M8.5,21 L15.5,21",
        Glyph.Link => "M5.5,5 L18.5,5 A2.5,2.5 0 0 1 21,7.5 L21,16.5 A2.5,2.5 0 0 1 18.5,19 L5.5,19 A2.5,2.5 0 0 1 3,16.5 L3,7.5 A2.5,2.5 0 0 1 5.5,5 Z M3,9.5 L21,9.5 M6,7.2 L6.2,7.2 M8.8,7.2 L9,7.2",
        Glyph.Globe => "M3.5,12 A8.5,8.5 0 1 1 20.5,12 A8.5,8.5 0 1 1 3.5,12 M8,12 A4,8.5 0 1 1 16,12 A4,8.5 0 1 1 8,12 M3.5,12 L20.5,12",
        Glyph.Pause => "M9,6 L9,18 M15,6 L15,18",
        Glyph.Clock => "M3.5,12 A8.5,8.5 0 1 1 20.5,12 A8.5,8.5 0 1 1 3.5,12 M12,7.5 L12,12 L15.5,14",
        Glyph.CloudOff => "M7,18 A4,4 0 0 1 7.4,10.05 A5,5 0 0 1 17,10 A4,4 0 0 1 17,18 Z M4,4 L20,20",
        Glyph.Disk => "M5.5,6 L18.5,6 L21,13 L21,18 L3,18 L3,13 Z M3,13 L21,13 M16.5,15.5 L17.5,15.5",
        Glyph.Screen => "M4,5 L20,5 L20,16 L4,16 Z M9,20 L15,20 M12,16 L12,20",
        _ => "M12,4 L21,19.5 L3,19.5 Z M12,10 L12,14 M12,17 L12,17.1",
    };

    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(new SolidColorBrush(Palette.Tile), null, new Rect(0, 0, 64, 64), 16, 16);
        var pen = new Pen(new SolidColorBrush(Palette.Sign), 1.7, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (context.PushTransform(Matrix.CreateScale(32.0 / 24, 32.0 / 24) * Matrix.CreateTranslation(16, 16)))
            context.DrawGeometry(null, pen, Geometry.Parse(Path_(_glyph)));
    }
}
