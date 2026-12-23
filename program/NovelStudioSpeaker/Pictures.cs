using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;

namespace NovelStudio.Speaker;

/// <summary><c>--pictures folder</c>: a picture of the window in every state, light and dark, at 100, 150 and 200 %; for looking, nothing else.</summary>
internal static class Pictures
{
    public static void Make(App app, string folder) => Dispatcher.UIThread.Post(async () =>
    {
        try { await AllAsync(folder); }
        catch (Exception e)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "error.txt"), e.ToString());
            app.Quit(1);
            return;
        }
        app.Quit();
    });

    private static async Task AllAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var german in new[] { true, false })
        {
            var t = new Texts(german);
            var (items, chosen) = Drives.Offer(t, [new(@"C:\", 126L << 30), new(@"D:\", 12L << 30), new(@"E:\", 239L << 30)]);
            var states = new (string Name, View View)[]
            {
                ("01-adresse-fehlt", View.Of(t, ViewKind.Address)),
                ("02-start", View.Of(t, ViewKind.Start)),
                ("03-wartet-auf-browser", View.Of(t, ViewKind.Browser)),
                ("04-laufwerk", View.Of(t, ViewKind.Drive) with { Drives = items, Chosen = chosen }),
                ("05-einrichten", View.Of(t, ViewKind.Setup, 0.43, t.SetupSentence(0.43, 8_500_000_000))),
                ("06-bereit", View.Of(t, ViewKind.Ready)),
                ("07-spricht", View.Of(t, ViewKind.Speaking)),
                ("08-wartet-auf-speicher", View.Of(t, ViewKind.Waiting)),
                ("09-spiel-geht-vor", View.Of(t, ViewKind.Game)),
                ("10-pausiert", View.Of(t, ViewKind.Paused)),
                ("11-nicht-erreichbar", View.Of(t, ViewKind.Offline)),
                ("12-getrennt", View.Of(t, ViewKind.Start, sentence: t.RefusedSentence)),
                ("13-keine-grafikkarte", View.Problem(t, ProblemException.NoCard)),
                ("14-zu-wenig-platz", View.Problem(t, ProblemException.DiskFull)),
                ("15-herunterladen-abgebrochen", View.Problem(t, ProblemException.DownloadFailed)),
                ("16-einrichten-fehlgeschlagen", View.Problem(t, ProblemException.InstallFailed)),
                ("17-windows-baustein-fehlt", View.Problem(t, ProblemException.InstallFailed, true)),
                ("18-sprechen-abgebrochen", View.Problem(t, ProblemException.WorkerStopped)),
                ("19-laufwerk-fehlt", View.DriveGone(t, "E:")),
            };
            foreach (var (name, view) in states)
                foreach (var dark in new[] { false, true })
                {
                    var file = $"{name}-{(dark ? "dunkel" : "hell")}";
                    if (german) await PictureAsync(folder, file, t, view, dark, false);
                    else if (name is "02-start" or "04-laufwerk" or "05-einrichten" or "09-spiel-geht-vor") await PictureAsync(folder, file + "-en", t, view, dark, false);
                }
            if (!german) continue;
            foreach (var dark in new[] { false, true })
                await PictureAsync(folder, $"02-start-{(dark ? "dunkel" : "hell")}-mit-fokus", t, states[1].View, dark, true);
        }
    }

    private static async Task PictureAsync(string folder, string name, Texts texts, View view, bool dark, bool focus)
    {
        var window = new MainWindow(texts) { RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light, ShowInTaskbar = false, Topmost = true };
        window.Show(view);
        window.Show();
        if (view.AsksAddress) window.TypeAddress("studio.example.com");
        if (focus) window.FocusButton();
        await Task.Delay(500);
        // the window as Windows draws it, with its title bar
        using (var whole = Grab(window.TryGetPlatformHandle()!.Handle)) whole.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
        // and the inside drawn at 150 and 200 %
        foreach (var scale in new[] { 1.5, 2.0 })
        {
            if (focus || name.EndsWith("-en", StringComparison.Ordinal)) break;
            var size = window.Inside.Bounds.Size;
            using var drawn = new RenderTargetBitmap(PixelSize.FromSize(size, scale), new Vector(96 * scale, 96 * scale));
            drawn.Render(window.Inside);
            drawn.Save(Path.Combine(folder, $"{name}-{scale * 100:0}.png"), PngBitmapEncoderOptions.Default);
        }
        window.Close();
    }

    private static WriteableBitmap Grab(nint window)
    {
        Native.GetWindowRect(window, out var at);
        // without the invisible border around it
        if (DwmGetWindowAttribute(window, 9, out var seen, 16) != 0) seen = at;
        int width = at.Right - at.Left, height = at.Bottom - at.Top;
        var info = new Header { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 };
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var section = CreateDIBSection(memory, ref info, 0, out var pixels, 0, 0);
        var previous = SelectObject(memory, section);
        PrintWindow(window, memory, 2);       // what is composed, too
        int left = seen.Left - at.Left, top = seen.Top - at.Top;
        var cut = new PixelSize(seen.Right - seen.Left, seen.Bottom - seen.Top);
        var bitmap = new WriteableBitmap(cut, new Vector(96, 96), PixelFormats.Bgra8888, AlphaFormat.Opaque);
        using (var target = bitmap.Lock())
        {
            var row = new byte[cut.Width * 4];
            for (var y = 0; y < cut.Height; y++)
            {
                Marshal.Copy(pixels + (y + top) * width * 4 + left * 4, row, 0, row.Length);
                for (var x = 3; x < row.Length; x += 4) row[x] = 255;
                Marshal.Copy(row, 0, target.Address + y * target.RowBytes, row.Length);
            }
        }
        SelectObject(memory, previous);
        DeleteObject(section);
        DeleteDC(memory);
        _ = ReleaseDC(0, screen);
        return bitmap;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Header
    {
        public int Size, Width, Height;
        public short Planes, Bits;
        public int Compression, ImageSize, XPels, YPels, Used, Important;
    }

    [DllImport("dwmapi")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out Native.Rect value, int size);
    [DllImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(nint window, nint hdc, uint flags);
    [DllImport("user32")]
    private static extern nint GetDC(nint window);
    [DllImport("user32")]
    private static extern int ReleaseDC(nint window, nint hdc);
    [DllImport("gdi32")]
    private static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32")]
    private static extern nint CreateDIBSection(nint hdc, ref Header info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32")]
    private static extern nint SelectObject(nint hdc, nint thing);
    [DllImport("gdi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint thing);
    [DllImport("gdi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(nint hdc);
}
