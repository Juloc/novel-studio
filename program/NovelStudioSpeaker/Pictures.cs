using System.Drawing.Imaging;

namespace NovelStudio.Speaker;

/// <summary><c>--pictures folder</c>: a picture of the window in every state, light and dark, German and English; for looking, nothing else.</summary>
internal static class Pictures
{
    public static int Make(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var german in new[] { true, false })
        {
            var t = new Texts(german);
            var states = new (string Name, View View)[]
            {
                ("01-adresse-fehlt", View.Of(t, ViewKind.Address)),
                ("02-start", View.Of(t, ViewKind.Start)),
                ("03-wartet-auf-browser", View.Of(t, ViewKind.Browser)),
                ("04-einrichten", View.Of(t, ViewKind.Setup, 0.43, t.SetupSentence(0.43, 8_500_000_000))),
                ("05-bereit", View.Of(t, ViewKind.Ready)),
                ("06-spricht", View.Of(t, ViewKind.Speaking)),
                ("07-wartet-auf-speicher", View.Of(t, ViewKind.Waiting)),
                ("08-pausiert", View.Of(t, ViewKind.Paused)),
                ("09-nicht-erreichbar", View.Of(t, ViewKind.Offline)),
                ("10-getrennt", View.Of(t, ViewKind.Start, sentence: t.RefusedSentence)),
                ("11-keine-grafikkarte", View.Problem(t, ProblemException.NoCard)),
                ("12-zu-wenig-platz", View.Problem(t, ProblemException.DiskFull)),
                ("13-herunterladen-abgebrochen", View.Problem(t, ProblemException.DownloadFailed)),
                ("14-einrichten-fehlgeschlagen", View.Problem(t, ProblemException.InstallFailed)),
                ("15-windows-baustein-fehlt", View.Problem(t, ProblemException.InstallFailed, true)),
                ("16-sprechen-abgebrochen", View.Problem(t, ProblemException.WorkerStopped)),
            };
            foreach (var (name, view) in states)
                foreach (var dark in new[] { false, true })
                    if (german) Picture(folder, $"{name}-{(dark ? "dunkel" : "hell")}", t, view, dark, 1);
                    else if (name is "02-start" or "04-einrichten" or "11-keine-grafikkarte") Picture(folder, $"{name}-{(dark ? "dunkel" : "hell")}-en", t, view, dark, 1);
            if (!german) continue;
            foreach (var scale in new[] { 1.5f, 2f })
                foreach (var dark in new[] { false, true })
                {
                    Picture(folder, $"04-einrichten-{(dark ? "dunkel" : "hell")}-{scale * 100:0}", t, states[3].View, dark, scale);
                    Picture(folder, $"01-adresse-fehlt-{(dark ? "dunkel" : "hell")}-{scale * 100:0}", t, states[0].View, dark, scale);
                }
            Picture(folder, "02-start-hell-mit-fokus", t, states[1].View, false, 1, true);
            Picture(folder, "02-start-dunkel-mit-fokus", t, states[1].View, true, 1, true);
        }
        return 0;
    }

    private static void Picture(string folder, string name, Texts texts, View view, bool dark, float scale, bool focus = false)
    {
        using var icon = Draw.TrayIcon(32);
        using var window = new MainWindow(texts, icon) { ForcedScale = scale, StartPosition = FormStartPosition.Manual, Location = new Point(40, 40), ShowInTaskbar = false, TopMost = true };
        window.Theme(dark);
        window.Show(view);
        if (view.AsksAddress) window.TypeAddress("studio.example.com");
        if (focus) window.ShowRing();
        window.Show();
        for (var i = 0; i < 12; i++)
        {
            Application.DoEvents();
            Thread.Sleep(20);
        }
        // the window as Windows draws it, with its title bar
        Native.GetWindowRect(window.Handle, out var at);
        using var bitmap = new Bitmap(at.Right - at.Left, at.Bottom - at.Top);
        using (var g = Graphics.FromImage(bitmap))
        {
            var hdc = g.GetHdc();
            Native.PrintWindow(window.Handle, hdc, 2);
            g.ReleaseHdc(hdc);
        }
        // without the invisible border around it
        _ = Native.DwmGetWindowAttribute(window.Handle, 9, out var seen, 16);
        var inside = Rectangle.Intersect(new Rectangle(seen.Left - at.Left, seen.Top - at.Top, seen.Right - seen.Left, seen.Bottom - seen.Top), new Rectangle(Point.Empty, bitmap.Size));
        using var cut = inside.IsEmpty ? (Bitmap)bitmap.Clone() : bitmap.Clone(inside, bitmap.PixelFormat);
        cut.Save(Path.Combine(folder, name + ".png"), ImageFormat.Png);
        window.Hide();
    }
}
