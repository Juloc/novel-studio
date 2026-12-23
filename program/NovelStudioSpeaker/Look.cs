using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;

using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace NovelStudio.Speaker;

/// <summary>
/// The colours and materials of base's look (base/src/Base.Ui/Kit/tokens.css) with the accent of the app (#e0a458), its oklch values
/// turned into sRGB once: flat fills, raised keys and plates with a lit upper and a darker lower edge, set-in fields.
/// </summary>
internal sealed class Palette
{
    public required Color Bg, Surface, Surface1, Surface2, Surface3, Text, Text2, AccentInk, AccentSoft, Ok, OkSoft, Danger, Key, Knob;
    public required BoxShadows RaisedNeutral, RaisedSmall, RaisedDown, Plate, SetIn;

    public static readonly Color Accent = Color.Parse("#E0A458"), OnAccent = Colors.Black, TileOk = Color.Parse("#20A04E");
    public static readonly BoxShadows RaisedAccent = BoxShadows.Parse("inset 0 1 0.4 0 #38FFFFFF, inset 0 -1.5 0.4 0 #C2883A, 0 8 18 -9 #B2BF8537"),
        RaisedAccentSmall = BoxShadows.Parse("inset 0 1 0.4 0 #38FFFFFF, inset 0 -1 0.4 0 #C2883A, 0 3 6 -4 #B2BF8537"),
        AccentDown = BoxShadows.Parse("inset 0 1 0.4 0 #1FFFFFFF, inset 0 -1 0.4 0 #C2883A"),
        RaisedOk = BoxShadows.Parse("inset 0 1 0.4 0 #4CFFFFFF, inset 0 -1.5 0.4 0 #007424, 0 3 7 -4 #99006C1A");

    private static readonly Palette Light = new()
    {
        Bg = Color.Parse("#FFFEFC"), Surface = Colors.White, Surface1 = Color.Parse("#FFF4E8"), Surface2 = Color.Parse("#FCEEDE"), Surface3 = Color.Parse("#F6E5D1"),
        Text = Color.Parse("#1A0F03"), Text2 = Color.Parse("#564430"), AccentInk = Color.Parse("#895200"), AccentSoft = Color.Parse("#1C9C6405"),
        Ok = Color.Parse("#00842C"), OkSoft = Color.Parse("#2600B954"), Danger = Color.Parse("#C10007"), Key = Colors.White, Knob = Colors.White,
        RaisedNeutral = BoxShadows.Parse("inset 0 1 0.4 0 #FFFFFF, inset 0 -1.5 0.4 0 #D4D4D4, 0 6 12 -7 #52484848"),
        RaisedSmall = BoxShadows.Parse("inset 0 1 0.4 0 #FFFFFF, inset 0 -1 0.4 0 #D4D4D4, 0 3 6 -4 #4C484848"),
        RaisedDown = BoxShadows.Parse("inset 0 1 0.4 0 #FFFFFF, inset 0 -1 0.4 0 #DECEBC"),
        Plate = BoxShadows.Parse("inset 0 1.5 0.4 0 #FFFFFF, inset 0 -1.5 0.4 0 #80D1C1B0, 0 14 30 -18 #6B7D4700, 0 2 6 -3 #2E7D4700"),
        SetIn = BoxShadows.Parse("inset 0 2 3 0 #29774A00, inset 0 -1.5 0.4 0 #FFFFFF"),
    };

    private static readonly Palette Dark = new()
    {
        Bg = Color.Parse("#070503"), Surface = Color.Parse("#17120B"), Surface1 = Color.Parse("#21190F"), Surface2 = Color.Parse("#2C2012"), Surface3 = Color.Parse("#372A19"),
        Text = Color.Parse("#F9F4EF"), Text2 = Color.Parse("#D7C8B6"), AccentInk = Color.Parse("#F4B76B"), AccentSoft = Color.Parse("#24EDB065"),
        Ok = Color.Parse("#00EC73"), OkSoft = Color.Parse("#2600EC73"), Danger = Color.Parse("#FF6467"), Key = Color.Parse("#372A19"), Knob = Color.Parse("#AEAEAE"),
        RaisedNeutral = BoxShadows.Parse("inset 0 1 0.4 0 #24FFFFFF, inset 0 -1.5 0.4 0 #80000000, 0 6 12 -7 #CC000000"),
        RaisedSmall = BoxShadows.Parse("inset 0 1 0.4 0 #24FFFFFF, inset 0 -1 0.4 0 #80000000, 0 3 6 -4 #BF000000"),
        RaisedDown = BoxShadows.Parse("inset 0 1 0.4 0 #24FFFFFF, inset 0 -1 0.4 0 #80000000"),
        Plate = BoxShadows.Parse("inset 0 1.5 0.4 0 #1FFFFFFF, 0 0 0 1 #12FFFFFF, 0 4 0 0 #8C000000, 0 14 30 -18 #99000000"),
        SetIn = BoxShadows.Parse("inset 0 2 3 0 #80000000, inset 0 -1.5 0.4 0 #14FFFFFF"),
    };

    public static Palette Of(bool dark) => dark ? Dark : Light;
}

/// <summary>The line drawings of the draft, on a grid of 24.</summary>
internal static class Icons
{
    private static string Path_(Glyph glyph) => glyph switch
    {
        Glyph.Headphones => "M4,15 L4,12 A8,8 0 0 1 20,12 L20,15 M5,14 A2,2 0 0 1 7.5,16 L7.5,18.5 A2,2 0 0 1 5,20.5 A2,2 0 0 1 3,18.5 L3,16 A2,2 0 0 1 5,14 Z M19,14 A2,2 0 0 1 21,16 L21,18.5 A2,2 0 0 1 19,20.5 A2,2 0 0 1 16.5,18.5 L16.5,16 A2,2 0 0 1 19,14 Z",
        Glyph.Download => "M12,4 L12,15 M7,10.5 L12,15.5 L17,10.5 M5,20 L19,20",
        Glyph.Check => "M5,12.5 L10,17.5 L19,7.5",
        Glyph.Microphone => "M9,6 A3,3 0 0 1 15,6 L15,11 A3,3 0 0 1 9,11 Z M5.5,11 A6.5,6.5 0 0 0 18.5,11 M12,17.5 L12,21",
        Glyph.Link => "M5.5,5 L18.5,5 A2.5,2.5 0 0 1 21,7.5 L21,16.5 A2.5,2.5 0 0 1 18.5,19 L5.5,19 A2.5,2.5 0 0 1 3,16.5 L3,7.5 A2.5,2.5 0 0 1 5.5,5 Z M3,9.5 L21,9.5 M6,7.2 L6.2,7.2 M8.8,7.2 L9,7.2",
        Glyph.Globe => "M3.5,12 A8.5,8.5 0 1 1 20.5,12 A8.5,8.5 0 1 1 3.5,12 M8,12 A4,8.5 0 1 1 16,12 A4,8.5 0 1 1 8,12 M3.5,12 L20.5,12",
        Glyph.Pause => "M9,6 L9,18 M15,6 L15,18",
        Glyph.Clock => "M3.5,12 A8.5,8.5 0 1 1 20.5,12 A8.5,8.5 0 1 1 3.5,12 M12,7.5 L12,12 L15.5,14",
        Glyph.CloudOff => "M7,18 A4,4 0 0 1 7.4,10.05 A5,5 0 0 1 17,10 A4,4 0 0 1 17,18 Z M4,4 L20,20",
        Glyph.Disk => "M5.5,6 L18.5,6 L21,13 L21,18 L3,18 L3,13 Z M3,13 L21,13",
        Glyph.Screen => "M4,5 L20,5 L20,16 L4,16 Z M9,20 L15,20 M12,16 L12,20",
        Glyph.Folder => "M3,7 A2,2 0 0 1 5,5 L9,5 L11,7 L19,7 A2,2 0 0 1 21,9 L21,17 A2,2 0 0 1 19,19 L5,19 A2,2 0 0 1 3,17 Z",
        _ => "M12,4 L21,19.5 L3,19.5 Z M12,10 L12,14 M12,17 L12,17.1",
    };

    public const string Play = "M8,5 L19,12 L8,19 Z";
    public const string Up = "M12,19 L12,5 M6,11 L12,5 L18,11";

    public static Control Make(Glyph glyph, double size, Color color) => Make(Path_(glyph), size, color);

    public static Control Make(string data, double size, Color color)
    {
        var path = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(data), Stroke = new SolidColorBrush(color), StrokeThickness = 2, StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round, Width = 24, Height = 24,
        };
        var box = new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { path } } };
        AutomationProperties.SetAccessibilityView(box, AccessibilityView.Raw);
        return box;
    }
}

internal static partial class Caption
{
    public static void Paint(nint window, Color back, Color text)
    {
        static int Ref(Color c) => c.R | (c.G << 8) | (c.B << 16);
        int backRef = Ref(back), textRef = Ref(text);
        _ = DwmSetWindowAttribute(window, 35, in backRef, 4);       // DWMWA_CAPTION_COLOR
        _ = DwmSetWindowAttribute(window, 36, in textRef, 4);       // DWMWA_TEXT_COLOR
    }

    [LibraryImport("dwmapi")]
    private static partial int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);
}

/// <summary>Nothing moves when Windows has animations switched off.</summary>
internal static partial class Motion
{
    public static bool On { get; } = !OperatingSystem.IsWindows() || Asked();

    private static bool Asked() => !SystemParametersInfoW(0x1042, 0, out var on, 0) || on != 0;       // SPI_GETCLIENTAREAANIMATION

    [DllImport("user32", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(uint action, uint parameter, out int value, uint change);
}

/// <summary>The parts of the look that are controls: they keep their keyboard and screen reader behaviour, only their face is ours.</summary>
internal static class Ui
{
    public static IBrush Brush(Color color) => new SolidColorBrush(color);

    public static Border Plate(Palette p, Control child) => new()
    {
        Background = Brush(p.Surface), CornerRadius = new CornerRadius(24), BoxShadow = p.Plate, Padding = new Thickness(18), Child = child,
    };

    public static Border SetIn(Palette p, Control child, Color fill, double radius = 16) => new()
    {
        Background = Brush(fill), CornerRadius = new CornerRadius(radius), BoxShadow = p.SetIn, Child = child,
    };

    public static void Ring(Control control, Palette p, double radius) =>
        control.FocusAdorner = new FuncTemplate<Control>(() => new Border
        {
            BorderBrush = Brush(p.AccentInk), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(radius + 4), Margin = new Thickness(-4),
        });

    /// <summary>A raised key, full round: white, or in the accent; pressed it goes down.</summary>
    public static Button Key(Palette p, string text, bool accent, Control? icon = null)
    {
        var button = new Button { Cursor = new Cursor(StandardCursorType.Hand), MinHeight = 42, HorizontalContentAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetName(button, text);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        if (icon is not null) row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        button.Content = row;
        button.Foreground = Brush(accent ? Palette.OnAccent : p.Text);
        var up = accent ? Palette.RaisedAccent : p.RaisedNeutral;
        var down = accent ? Palette.AccentDown : p.RaisedDown;
        var face = new Border
        {
            Background = Brush(accent ? Palette.Accent : p.Key), CornerRadius = new CornerRadius(99), BoxShadow = up,
            MinHeight = 42, Padding = new Thickness(20, 0),
        };
        button.Template = new FuncControlTemplate<Button>((owner, names) =>
        {
            var content = new ContentPresenter { Name = "PART_Face", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            content[!ContentPresenter.ContentProperty] = owner[!ContentControl.ContentProperty];
            content[!ContentPresenter.ForegroundProperty] = owner[!TemplatedControl.ForegroundProperty];
            names.Register("PART_Face", content);
            face.Child = content;
            return face;
        });
        button.PropertyChanged += (_, e) =>
        {
            if (e.Property == Button.IsPressedProperty)
            {
                face.BoxShadow = button.IsPressed ? down : up;
                face.RenderTransform = button.IsPressed ? new TranslateTransform(0, 1) : null;
            }
            else if (e.Property == InputElement.IsEnabledProperty) button.Opacity = button.IsEnabled ? 1 : 0.5;
        };
        Ring(button, p, 21);
        return button;
    }

    public static ToggleButton Switch(Palette p, string name, bool on)
    {
        var knob = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        if (Motion.On) knob.Transitions = [new ThicknessTransition { Property = Layoutable.MarginProperty, Duration = TimeSpan.FromMilliseconds(180) }];
        var track = SetIn(p, knob, p.Surface2, 99);
        (track.Width, track.Height) = (52, 30);
        var toggle = new ToggleButton { IsChecked = on, Cursor = new Cursor(StandardCursorType.Hand), Width = 52, Height = 30 };
        AutomationProperties.SetName(toggle, name);
        toggle.Template = new FuncControlTemplate<ToggleButton>((_, _) => track);
        void Paint()
        {
            var checkedNow = toggle.IsChecked == true;
            knob.Margin = new Thickness(checkedNow ? 25 : 3, 0, 0, 0);
            knob.Background = Brush(checkedNow ? Palette.Accent : p.Knob);
            knob.BoxShadow = checkedNow ? Palette.RaisedAccentSmall : p.RaisedSmall;
        }
        toggle.IsCheckedChanged += (_, _) => Paint();
        Paint();
        Ring(toggle, p, 15);
        return toggle;
    }

    public static ProgressBar Bar(Palette p)
    {
        var bar = new ProgressBar { Height = 14, MinHeight = 14, MinWidth = 0, Maximum = 1, Focusable = false };
        bar.Template = new FuncControlTemplate<ProgressBar>((_, names) =>
        {
            var fill = new Border
            {
                Name = "PART_Indicator", Background = Brush(Palette.Accent), CornerRadius = new CornerRadius(7), BoxShadow = Palette.RaisedAccentSmall,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            if (Motion.On) fill.Transitions = [new DoubleTransition { Property = Layoutable.WidthProperty, Duration = TimeSpan.FromMilliseconds(300) }];
            names.Register("PART_Indicator", fill);
            var track = SetIn(p, fill, p.Surface2, 7);
            track.ClipToBounds = true;
            return track;
        });
        return bar;
    }
}
