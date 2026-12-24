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

    private static (string Name, View View)[] States(Texts t)
    {
        const long G = 1_000_000_000;
        var plan = new FolderPlan(@"E:\Novel Studio Stimmen", 239L << 30, 465L << 30, FolderRefusal.None, true);
        SetupProgress Setup(long libraries, long install, long models, int percent, long? speed, int? left, string now, bool installing = false) =>
            new(installing ? "models" : "libraries", 0, 0, new Parts(new(libraries, 3_100_000_000), new(install, 53), new(models, 10_700_000_000)), percent, speed, left, now, installing);
        var next = new NowChapter[]
        {
            new("Der kleine Leuchtturm", "13", 0, 188) { Id = Guid.NewGuid() },
            new("", "", 0, 240) { Own = false },
            new("Der kleine Leuchtturm", "14", 68, 240) { Id = Guid.NewGuid() },
        };
        var speaking = new Speaking("Der kleine Leuchtturm", "12", 48, 212, 14) { VoicesDone = 4, VoicesTotal = 4, Figure = "Mira", Number = 49, Text = "Das Licht ist wieder aus, sagte sie leise." };
        var work = new Work(speaking, next, @"E:\Novel Studio Stimmen", 14 * G, true, true);
        var idle = work with { Chapter = null, Next = [] };
        View Working(ViewKind kind, Work w) => View.Of(t, kind) with { Work = w };
        return
        [
            ("01-adresse-fehlt", View.Of(t, ViewKind.Address)),
            ("02-verbinden", View.Of(t, ViewKind.Start) with { Address = "https://novel.example.com" }),
            ("03-wartet-auf-browser", View.Of(t, ViewKind.Browser)),
            ("04-ordner", View.Of(t, ViewKind.Folder) with { Plan = plan }),
            ("05-ordner-abgelehnt", View.Of(t, ViewKind.Folder) with { Plan = plan with { Path = @"E:\Voll", Free = 5L << 30, Refusal = FolderRefusal.TooSmall } }),
            ("06-einrichten-laden", View.Of(t, ViewKind.Setup) with { Setup = Setup(1_900_000_000, 0, 0, 12, 64_000_000, 780, "torch-2.9.1+cu128") }),
            ("07-einrichten-einbauen-und-stimmen", View.Of(t, ViewKind.Setup) with { Setup = Setup(3_100_000_000, 19, 4_200_000_000, 47, 68_000_000, 180, "transformers", true) }),
            ("08-einrichten-pausiert", View.Of(t, ViewKind.Paused, t.SetupPausedSentence) with { Setup = Setup(3_100_000_000, 53, 4_200_000_000, 52, null, null, "") }),
            ("09-bereit", Working(ViewKind.Ready, idle)),
            ("10-spricht", Working(ViewKind.Speaking, work)),
            ("11-spricht-ohne-now", Working(ViewKind.Speaking, idle)),
            ("11a-stimmen", Working(ViewKind.Speaking, work with { Chapter = speaking with { Step = "voices", Done = 0, VoicesDone = 1, Minutes = null, Text = null, Figure = null, Number = null } })),
            ("11b-zusammensetzen", Working(ViewKind.Speaking, work with { Chapter = speaking with { Step = "mixing", Done = 212, Minutes = null, Text = null } })),
            ("11f-uebersetzt", Working(ViewKind.Speaking, work with { Chapter = new Speaking("Der kleine Leuchtturm", "12", 54, 180, null) { Step = "translating", Translation = true } })),
            ("11g-nach-dem-uebersetzen", Working(ViewKind.Speaking, work with { Chapter = speaking with { Translation = true } })),
            ("11c-laedt-modell", Working(ViewKind.Speaking, work with { Chapter = speaking with { Step = "voices", Done = 0, VoicesDone = 0, Minutes = null, Text = null }, Loading = true, Hint = t.LoadingModel })),
            ("11d-fremdes-kapitel", Working(ViewKind.Speaking, work with { Chapter = new Speaking("", "", 12, 90, 6) { Own = false, VoicesDone = 3, VoicesTotal = 3 } })),
            ("11e-speicher-mit-zahlen", Working(ViewKind.Waiting, idle with { Hint = t.MemoryShort(1.2, 5.3) })),
            ("12-wartet-auf-speicher", Working(ViewKind.Waiting, idle)),
            ("13-spiel-geht-vor", Working(ViewKind.Game, idle)),
            ("14-pausiert", Working(ViewKind.Paused, idle)),
            ("15-nicht-erreichbar", Working(ViewKind.Offline, idle)),
            ("16-getrennt", View.Of(t, ViewKind.Start, t.RefusedSentence) with { Address = "https://novel.example.com" }),
            ("17-keine-grafikkarte", View.Problem(t, ProblemException.NoCard)),
            ("18-zu-wenig-platz", View.Problem(t, ProblemException.DiskFull, false, "E:")),
            ("19-herunterladen-abgebrochen", View.Problem(t, ProblemException.DownloadFailed)),
            ("20-einrichten-fehlgeschlagen", View.Problem(t, ProblemException.InstallFailed)),
            ("21-windows-baustein-fehlt", View.Problem(t, ProblemException.InstallFailed, true)),
            ("22-sprechen-abgebrochen", View.Problem(t, ProblemException.WorkerStopped)),
            ("23-ordner-nicht-da", View.DriveGone(t, "E:")),
            ("24-verschieben", View.Of(t, ViewKind.Moving) with { Fraction = 0.43 }),
        ];
    }

    private static async Task AllAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var size in new[] { 16, 20, 24, 32 })
            foreach (var (name, state, percent) in new[] { ("bereit", TrayState.Idle, 0), ("arbeitet", TrayState.Working, 23), ("arbeitet-voll", TrayState.Working, 80), ("pausiert", TrayState.Paused, 23) })
            {
                using var icon = TrayArt.Draw(new TrayPicture(state, percent, size));
                icon.Save(Path.Combine(folder, $"tray-{name}-{size}.png"), PngBitmapEncoderOptions.Default);
            }
        foreach (var german in new[] { true, false })
        {
            var t = new Texts(german);
            foreach (var (name, view) in States(t))
                foreach (var dark in new[] { false, true })
                {
                    var file = $"{name}-{(dark ? "dunkel" : "hell")}";
                    if (german) await PictureAsync(folder, file, t, view, dark, false);
                    else if (name is "02-verbinden" or "04-ordner" or "07-einrichten-einbauen-und-stimmen" or "10-spricht") await PictureAsync(folder, file + "-en", t, view, dark, false);
                }
            if (!german) continue;
            foreach (var dark in new[] { false, true })
                await PictureAsync(folder, $"02-verbinden-{(dark ? "dunkel" : "hell")}-mit-fokus", t, States(t)[1].View, dark, true);
        }
    }

    private static async Task PictureAsync(string folder, string name, Texts texts, View view, bool dark, bool focus)
    {
        var window = new MainWindow(texts) { RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light, ShowInTaskbar = false };
        window.Show(view);
        window.Show();
        window.Show(view);
        if (name.StartsWith("07-", StringComparison.Ordinal)) window.ShowDetails();
        if (focus) window.FocusButton();
        await Task.Delay(700);
        var handle = window.TryGetPlatformHandle()!.Handle;
        // the window as Windows draws it, with its title bar
        using (var whole = Grab(handle)) whole.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
        // and as on a screen at 150 and 200 %: the window is told that its screen changed, and draws itself anew
        foreach (var dpi in new[] { 144, 192 })
        {
            if (focus || name.EndsWith("-en", StringComparison.Ordinal)) break;
            Native.GetWindowRect(handle, out var at);
            var grown = new Native.Rect { Left = at.Left, Top = at.Top, Right = at.Right, Bottom = at.Bottom };
            SendMessageW(handle, 0x02E0, dpi | (dpi << 16), ref grown);       // WM_DPICHANGED
            await Task.Delay(700);
            using var drawn = Grab(handle);
            drawn.Save(Path.Combine(folder, $"{name}-{dpi * 100 / 96}.png"), PngBitmapEncoderOptions.Default);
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

    [DllImport("user32")]
    private static extern nint SendMessageW(nint window, uint message, nint w, ref Native.Rect l);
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
