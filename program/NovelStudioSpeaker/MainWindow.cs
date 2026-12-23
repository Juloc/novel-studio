using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace NovelStudio.Speaker;

/// <summary>The small window: it only draws a <see cref="View"/> and tells when the one button is pressed.</summary>
internal sealed class MainWindow : Window
{
    private readonly Tile _tile = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _heading = Line(18, 24, FontWeight.SemiBold), _sentence = Line(14, 21, FontWeight.Normal);
    private readonly TextBox _address = new() { Height = 36, MinHeight = 36, FontSize = 14, TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(8) };
    private readonly ComboBox _drives = new() { Height = 36, MinHeight = 36, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(8) };
    private readonly ProgressBar _bar = new() { Height = 6, MinHeight = 6, MinWidth = 0, Maximum = 1, CornerRadius = new CornerRadius(3), Foreground = new SolidColorBrush(Palette.Fill), Focusable = false };
    private readonly Panel _middle = new();
    private readonly Button _button = new()
    {
        Height = 36, FontSize = 14, FontWeight = FontWeight.SemiBold, Padding = new Thickness(20, 0), CornerRadius = new CornerRadius(8), IsDefault = true,
        HorizontalAlignment = HorizontalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        Cursor = new Cursor(StandardCursorType.Hand),
    };
    private readonly Border _root;
    private View _view;

    public MainWindow(Texts texts)
    {
        _view = View.Of(texts, ViewKind.Starting);
        Title = "Novel Studio";
        using (var icon = typeof(MainWindow).Assembly.GetManifestResourceStream("app.ico")!) Icon = new WindowIcon(icon);
        Width = 400;
        Height = 300;
        CanResize = false;
        CanMaximize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        AutomationProperties.SetName(_address, texts.AddressLabel);
        AutomationProperties.SetName(_drives, texts.DriveName);
        AutomationProperties.SetLiveSetting(_heading, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_sentence, AutomationLiveSetting.Polite);
        _middle.Children.AddRange([_bar, _address, _drives]);
        var stack = new StackPanel { Spacing = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(32, 12) };
        stack.Children.AddRange([_tile, _heading, _sentence, _middle, _button]);
        Content = _root = new Border { Child = stack };

        _button.Click += (_, _) => Pressed?.Invoke(_view.AsksAddress ? _address.Text : (_drives.SelectedItem as ComboBoxItem)?.Tag as string);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Hide();
        };
        ActualThemeVariantChanged += (_, _) => Paint();
        Paint();
        Show(_view);
    }

    public event Action<string?>? Pressed;

    /// <summary>The whole inside, for a picture at another scale.</summary>
    public Control Inside => _root;

    private static TextBlock Line(double size, double height, FontWeight weight) =>
        new() { FontSize = size, LineHeight = height, FontWeight = weight, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };

    public void Show(View view)
    {
        var before = _view;
        _view = view;
        _tile.Glyph = view.Glyph;
        _heading.Text = view.Heading;
        _sentence.Text = view.Sentence;
        _button.Content = view.Button;
        AutomationProperties.SetName(_button, view.Button);
        var list = view.Drives is not null;
        _address.IsVisible = view.AsksAddress;
        _drives.IsVisible = list;
        // the bar keeps its place when there is no progress
        _bar.IsVisible = !view.AsksAddress && !list;
        _bar.Opacity = view.Progress is null ? 0 : 1;
        _bar.IsIndeterminate = view.Progress < 0;
        _bar.Value = view.Progress is >= 0 ? view.Progress.Value : 0;
        AutomationProperties.SetName(_bar, view.Progress is >= 0 ? $"{Texts.Percent(view.Progress.Value)} %" : view.Heading);
        AutomationProperties.SetAccessibilityView(_bar, view.Progress is null ? Avalonia.Automation.AccessibilityView.Raw : Avalonia.Automation.AccessibilityView.Default);
        _middle.Height = view.AsksAddress || list ? 36 : 6;
        if (list && !ReferenceEquals(before.Drives, view.Drives))
        {
            var items = view.Drives!.Select(d => new ComboBoxItem { Content = d.Label, Tag = d.Root, IsEnabled = d.Selectable, HorizontalContentAlignment = HorizontalAlignment.Center }).ToList();
            _drives.ItemsSource = items;
            _drives.SelectedItem = items.FirstOrDefault(i => (string)i.Tag! == view.Chosen);
        }
        _button.IsEnabled = !list || view.Chosen is not null;
        if (view.AsksAddress && !before.AsksAddress) _address.Focus();
    }

    // the colours of the approved design, on top of the Fluent theme
    private void Paint()
    {
        var colors = Palette.Of(ActualThemeVariant == ThemeVariant.Dark);
        Background = _root.Background = new SolidColorBrush(colors.Window);
        _heading.Foreground = new SolidColorBrush(colors.Text);
        _sentence.Foreground = new SolidColorBrush(colors.Muted);
        _bar.Background = new SolidColorBrush(colors.Track);
        void Set(string key, Color color) => Resources[key] = new SolidColorBrush(color);
        foreach (var (state, fill) in new[] { ("", Palette.Button), ("PointerOver", Palette.ButtonOver), ("Pressed", Palette.ButtonOver) })
        {
            Set("ButtonBackground" + state, fill);
            Set("ButtonForeground" + state, Palette.ButtonText);
            Set("ButtonBorderBrush" + state, fill);
        }
        foreach (var state in new[] { "", "PointerOver", "Focused" })
        {
            Set("TextControlBackground" + state, colors.Window);
            Set("TextControlForeground" + state, colors.Text);
            Set("TextControlBorderBrush" + state, state == "Focused" ? Palette.Fill : colors.FieldLine);
        }
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            Set("ComboBoxBackground" + state, colors.Window);
            Set("ComboBoxBorderBrush" + state, colors.FieldLine);
            Set("ComboBoxForeground" + state, colors.Text);
        }
        _button.FocusAdorner = Ring(colors.Text, 10);
        _drives.FocusAdorner = Ring(colors.Text, 10);
    }

    private static FuncTemplate<Control> Ring(Color color, double radius) =>
        new(() => new Border { BorderBrush = new SolidColorBrush(color), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(radius), Margin = new Thickness(-4) });

    /// <summary>For a picture: the focus as the keyboard gives it, and a typed address.</summary>
    public void FocusButton() => _button.Focus(NavigationMethod.Tab);

    public void TypeAddress(string text)
    {
        _address.Text = text;
        _address.CaretIndex = text.Length;
    }

    // closing the window keeps the program running beside the clock
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (e.CloseReason == WindowCloseReason.WindowClosing && !e.IsProgrammatic)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }
}
