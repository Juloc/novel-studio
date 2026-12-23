using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace NovelStudio.Speaker;

/// <summary>
/// The icon beside the clock, drawn from the mark of the app (the headphones on cream) at the size Windows shows it: a ring round it
/// fills with the percent; paused, the headphones give way to the two bars.
/// </summary>
internal static partial class TrayArt
{
    private static readonly Color Disc = Color.Parse("#FCEEDE"), Track = Color.Parse("#E3C9A0"), Fill = Color.Parse("#C9780A"), Ink = Color.Parse("#6B3F00");

    private const string Headphones = "M4,15 L4,12 A8,8 0 0 1 20,12 L20,15 M5,14 A2,2 0 0 1 7.5,16 L7.5,18.5 A2,2 0 0 1 5,20.5 A2,2 0 0 1 3,18.5 L3,16 A2,2 0 0 1 5,14 Z M19,14 A2,2 0 0 1 21,16 L21,18.5 A2,2 0 0 1 19,20.5 A2,2 0 0 1 16.5,18.5 L16.5,16 A2,2 0 0 1 19,14 Z";
    private const string Bars = "M8,5 L8,19 M16,5 L16,19";

    public static RenderTargetBitmap Draw(TrayPicture picture)
    {
        var size = picture.Size;
        var ring = Ring.Of(picture.Percent, size);
        var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        using var context = bitmap.CreateDrawingContext();
        var middle = new Point(size / 2.0, size / 2.0);
        context.DrawEllipse(new SolidColorBrush(Disc), null, middle, size / 2.0, size / 2.0);
        context.DrawEllipse(null, new Pen(new SolidColorBrush(Track), ring.Thickness), middle, ring.Radius, ring.Radius);
        var fill = new Pen(new SolidColorBrush(Fill), ring.Thickness);
        if (ring.Sweep >= 360) context.DrawEllipse(null, fill, middle, ring.Radius, ring.Radius);
        else if (ring.Sweep > 0)
        {
            var arc = new StreamGeometry();
            using (var path = arc.Open())
            {
                path.BeginFigure(new Point(size / 2.0, size / 2.0 - ring.Radius), false);
                path.ArcTo(new Point(ring.EndX, ring.EndY), new Size(ring.Radius, ring.Radius), 0, ring.Large, SweepDirection.Clockwise);
                path.EndFigure(false);
            }
            context.DrawGeometry(null, fill, arc);
        }
        // inside the ring; the line gets thicker the smaller the icon is, so it can still be told apart
        var paused = picture.State == TrayState.Paused;
        var box = (size - 2 * ring.Thickness) * (paused ? 0.7 : 0.8);
        var scale = box / 24;
        var line = Math.Max(2.2, 1.25 / scale);
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(middle.X - box / 2, middle.Y - box / 2)))
            context.DrawGeometry(null, new Pen(new SolidColorBrush(Ink), line, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Geometry.Parse(paused ? Bars : Headphones));
        return bitmap;
    }

    /// <summary>The size of an icon beside the clock at the scaling of the taskbar: 16, 20, 24, 32.</summary>
    public static int Size()
    {
        if (!OperatingSystem.IsWindows()) return 16;
        var bar = FindWindowW("Shell_TrayWnd", null);
        var dpi = bar == 0 ? 0 : GetDpiForWindow(bar);
        var size = GetSystemMetricsForDpi(49, dpi == 0 ? GetDpiForSystem() : dpi);       // SM_CXSMICON
        return size > 0 ? size : 16;
    }

    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowW(string name, string? title);
    [LibraryImport("user32")]
    private static partial uint GetDpiForWindow(nint window);
    [LibraryImport("user32")]
    private static partial uint GetDpiForSystem();
    [LibraryImport("user32")]
    private static partial int GetSystemMetricsForDpi(int index, uint dpi);
}
