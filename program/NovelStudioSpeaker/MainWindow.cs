using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;

namespace NovelStudio.Speaker;

/// <summary>
/// The window of the approved draft: it only draws a <see cref="View"/> and tells what is pressed. A layout is built once for a kind
/// of view and its texts and bars are updated in place, so the focus and the screen reader are not disturbed by progress.
/// </summary>
internal sealed class MainWindow : Window
{
    private readonly Texts _t;
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    private readonly List<Action<View>> _updates = [];
    private View _view;
    private string _layout = "";
    private bool _details;
    private TextBox? _address;
    private Button? _main;

    public MainWindow(Texts texts)
    {
        _t = texts;
        _view = View.Of(texts, ViewKind.Starting);
        Title = texts.WindowTitle;
        using (var icon = typeof(MainWindow).Assembly.GetManifestResourceStream("app.ico")!) Icon = new WindowIcon(icon);
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        CanMaximize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 15;
        Content = _scroll;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Hide();
        };
        ActualThemeVariantChanged += (_, _) => Redraw();
        Opened += (_, _) =>
        {
            PaintCaption();
            // on a small screen at 200 % the window is not taller than the screen: then it scrolls
            if (Screens.ScreenFromWindow(this) is { } screen) MaxHeight = screen.WorkingArea.Height / screen.Scaling - 40;
        };
        Show(_view);
    }

    public event Action<string?>? Pressed;
    public event Action? ChangeAddress, OpenApp;
    public event Action<string>? FolderPicked;
    public event Action<Guid>? SpeakNow;
    public event Action<bool>? GamesFirst, Autostart;

    /// <summary>The whole inside, for a picture at another scale.</summary>
    public Control Inside => (Control)_scroll.Content!;

    private Palette P => Palette.Of(ActualThemeVariant == ThemeVariant.Dark);

    public void Show(View view)
    {
        _view = view;
        var layout = string.Join('|', view.Kind, ActualThemeVariant, _details, view.Setup is not null, view.Plan?.Refusal, view.Plan?.Path, view.Address,
            view.Work is { } w ? $"{w.Chapter?.Chapter}/{w.Chapter?.Novel}/{w.Chapter?.Own}/{w.Chapter?.Translating}/{w.Chapter?.Translation}/{string.Join(',', w.Next)}/{w.Folder}/{w.Notice}" : "", view.Kind == ViewKind.Address ? view.Sentence : "");
        if (layout != _layout)
        {
            _layout = layout;
            Build();
        }
        foreach (var update in _updates) update(view);
    }

    private void Redraw()
    {
        _layout = "";
        Show(_view);
    }

    // ---- the parts of the draft ----

    private TextBlock Text(string text, double size = 15, FontWeight weight = FontWeight.Normal, Color? color = null, bool numbers = false)
    {
        var block = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Brush(color ?? P.Text),
            LineHeight = Math.Round(size * 1.4), VerticalAlignment = VerticalAlignment.Center,
        };
        if (numbers) block.FontFeatures = [FontFeature.Parse("tnum")];
        return block;
    }

    private TextBlock Muted(string text, double size = 13.5) => Text(text, size, color: P.Text2);

    private static StackPanel Stack(double spacing, params Control?[] children)
    {
        var panel = new StackPanel { Spacing = spacing };
        panel.Children.AddRange(children.OfType<Control>());
        return panel;
    }

    // one column that takes what is left, the others as wide as they are
    private static Grid Row(double gap, int wide, params Control[] children)
    {
        var grid = new Grid { ColumnSpacing = gap };
        for (var i = 0; i < children.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(i == wide ? GridLength.Star : GridLength.Auto));
            Grid.SetColumn(children[i], i);
            grid.Children.Add(children[i]);
        }
        return grid;
    }

    private Control Head(Glyph glyph, string heading, string sentence)
    {
        var tile = new Border
        {
            Width = 58, Height = 58, CornerRadius = new CornerRadius(18), Background = Ui.Brush(Palette.Accent), BoxShadow = Palette.RaisedAccent,
            Child = Icons.Make(glyph, 30, Palette.OnAccent), VerticalAlignment = VerticalAlignment.Center,
        };
        var title = Text(heading, 23, FontWeight.Bold);
        title.LetterSpacing = -0.46;
        AutomationProperties.SetLiveSetting(title, AutomationLiveSetting.Polite);
        AutomationProperties.SetHeadingLevel(title, 1);
        var line = Muted(sentence, 15);
        line.IsVisible = sentence.Length > 0;
        AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
        _updates.Add(v =>
        {
            if (v.Work?.Chapter is not null) return;       // then the chapter stands there
            title.Text = v.Heading;
            line.Text = v.Sentence;
        });
        return Row(16, 1, tile, Stack(3, title, line));
    }

    private Button Main(string text, bool accent = true)
    {
        var button = Ui.Key(P, text, accent);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.IsDefault = true;
        button.Click += (_, _) => Pressed?.Invoke(_view.AsksAddress ? _address?.Text : null);
        _main = button;
        return button;
    }

    private Button Small(string text, Action act, Control? icon = null)
    {
        var button = Ui.Key(P, text, false, icon);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Click += (_, _) => act();
        return button;
    }

    private void Build()
    {
        var focused = FocusManager?.GetFocusedElement() is Control had ? AutomationProperties.GetName(had) : null;
        var v = _view;
        var p = P;
        _updates.Clear();
        _address = null;
        _main = null;
        Background = Ui.Brush(p.Bg);
        PaintCaption();
        var page = new StackPanel { Spacing = 18, Margin = new Thickness(24, 26, 24, 24) };
        if (v.Work is { } work) WorkPage(page, v, work);
        else if (v.Setup is not null || v.Kind == ViewKind.Setup) SetupPage(page, v);
        else
            switch (v.Kind)
            {
                case ViewKind.Start: StartPage(page, v); break;
                case ViewKind.Address: AddressPage(page, v); break;
                case ViewKind.Folder: FolderPage(page, v); break;
                case ViewKind.Moving:
                    var bar = Ui.Bar(p);
                    _updates.Add(x => Progress(bar, x.Fraction ?? 0));
                    page.Children.AddRange([Head(v.Glyph, v.Heading, v.Sentence), bar]);
                    break;
                case ViewKind.Starting: page.Children.Add(Head(v.Glyph, v.Heading, v.Sentence)); break;
                default:
                    page.Children.AddRange([Head(v.Glyph, v.Heading, v.Sentence), Main(v.Button, v.Kind != ViewKind.Browser)]);
                    break;
            }
        _scroll.Content = new Border { Background = Ui.Brush(p.Bg), Child = page };
        if (focused is not null)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => Find(page, focused)?.Focus());
    }

    private static Control? Find(Control root, string name) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).OfType<Control>().FirstOrDefault(c => c.Focusable && AutomationProperties.GetName(c) == name);

    private void Progress(Avalonia.Controls.ProgressBar bar, double fraction)
    {
        bar.Value = Math.Clamp(fraction, 0, 1);
        AutomationProperties.SetName(bar, _t.ProgressName(Texts.Percent(fraction)));
    }

    private void StartPage(StackPanel page, View v)
    {
        var host = Uri.TryCreate(v.Address, UriKind.Absolute, out var uri) ? uri.Authority : v.Address ?? "";
        var change = Small(_t.ChangeButton, () => ChangeAddress?.Invoke());
        var hint = Muted(_t.ConnectHint);
        page.Children.AddRange([
            Head(v.Glyph, v.Heading, v.Sentence),
            Ui.Plate(P, Row(12, 0, Stack(0, Text(host, 15, FontWeight.SemiBold), Muted(_t.YourSite)), change)),
            Main(v.Button), hint]);
    }

    private void AddressPage(StackPanel page, View v)
    {
        var p = P;
        _address = new TextBox
        {
            Text = v.Address, Height = 46, MinHeight = 46, FontSize = 15, Padding = new Thickness(14, 0), VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(16), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Ui.Brush(p.Text),
            PlaceholderText = "https://studio.example.com",
        };
        // the field is the set-in plate around it: the box itself draws nothing
        foreach (var state in new[] { "", "PointerOver", "Focused" })
        {
            _address.Resources["TextControlBackground" + state] = Brushes.Transparent;
            _address.Resources["TextControlBorderBrush" + state] = Brushes.Transparent;
        }
        _address.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        _address.Resources["TextControlForegroundFocused"] = Ui.Brush(p.Text);
        AutomationProperties.SetName(_address, _t.AddressLabel);
        Ui.Ring(_address, p, 16);
        _address.CaretIndex = v.Address?.Length ?? 0;
        page.Children.AddRange([Head(v.Glyph, v.Heading, v.Sentence), Ui.SetIn(p, _address, p.Surface1), Main(v.Button)]);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _address?.Focus());
    }

    private void FolderPage(StackPanel page, View v)
    {
        var p = P;
        var plan = v.Plan;
        var path = Text(plan?.Path ?? "–", 15, FontWeight.Medium);
        var field = Ui.SetIn(p, new Border { Padding = new Thickness(14, 10), Child = path }, p.Surface1);
        field.MinHeight = 46;
        var choose = Small(_t.ChooseFolderButton, () => _ = PickAsync(), Icons.Make(Glyph.Folder, 18, p.Text));
        var card = Stack(14, Text(_t.FolderTitle, 15, FontWeight.Bold), Row(10, 0, field, choose));
        if (plan is not null)
        {
            var drive = (System.IO.Path.GetPathRoot(plan.Path) ?? plan.Path).TrimEnd('\\', '/');
            if (plan.Size > 0)
            {
                var bar = Ui.Bar(p);
                var used = Math.Min(1, (double)(plan.Size - plan.Free + FolderRules.FinalBytes) / plan.Size);
                bar.Value = used;
                AutomationProperties.SetName(bar, _t.UsedName(Texts.Percent(used)));
                card.Children.Add(bar);
            }
            var line = plan.Ok ? Muted(_t.FolderRoom(drive, plan.Free)) : Text(_t.Refusal(plan.Refusal, drive), 13.5, FontWeight.SemiBold, p.Danger);
            AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Assertive);
            card.Children.Add(line);
        }
        var main = Main(v.Button);
        main.IsEnabled = plan is { Ok: true };
        page.Children.AddRange([Head(v.Glyph, v.Heading, v.Sentence), Ui.Plate(p, card), main]);
    }

    private async Task PickAsync()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = _t.FolderPickerTitle, AllowMultiple = false });
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path) FolderPicked?.Invoke(path);
    }

    private void SetupPage(StackPanel page, View v)
    {
        var p = P;
        var card = new StackPanel { Spacing = 14 };

        // three number tiles
        var tiles = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 10 };
        TextBlock Tile(int column, string label)
        {
            var value = Text("–", 19, FontWeight.Bold, numbers: true);
            var box = Ui.SetIn(p, new Border { Padding = new Thickness(12, 10), Child = Stack(0, value, Muted(label, 12.5)) }, p.Surface1);
            Grid.SetColumn(box, column);
            tiles.Children.Add(box);
            return value;
        }
        var percent = Tile(0, _t.Overall);
        var speed = Tile(1, _t.Tempo);
        var left = Tile(2, _t.TimeLeft);
        var bar = Ui.Bar(p);

        // the three steps, shown from the start
        var steps = new StackPanel { Spacing = 12 };
        var rows = new (Border Badge, TextBlock Value)[3];
        var names = new[] { _t.PartLibraries, _t.PartInstall, _t.PartModels };
        for (var i = 0; i < 3; i++)
        {
            var badge = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(11), VerticalAlignment = VerticalAlignment.Center };
            var value = Text("", 13.5, color: p.Text2, numbers: true);
            rows[i] = (badge, value);
            var row = Row(12, 1, badge, Text(names[i], 15, FontWeight.SemiBold), value);
            steps.Children.Add(row);
        }

        var now = Muted("");
        var details = Small(_details ? _t.Less : _t.Details, () =>
        {
            _details = !_details;
            Redraw();
        });
        card.Children.AddRange([tiles, bar, steps, Row(12, 0, now, details)]);

        var other = v.Kind == ViewKind.Paused
            ? Small(_t.ContinueButton, () => Pressed?.Invoke(null), Icons.Make(Icons.Play, 18, p.Text))
            : Small(_t.PauseButton, () => Pressed?.Invoke(null), Icons.Make(Glyph.Pause, 18, p.Text));
        var background = Ui.Key(p, _t.BackgroundButton, true);
        background.HorizontalAlignment = HorizontalAlignment.Stretch;
        background.Click += (_, _) => Hide();
        page.Children.AddRange([Head(v.Glyph, v.Heading, v.Sentence), Ui.Plate(p, card), Row(10, 1, other, background)]);

        var shown = new int[] { -1, -1, -1 };
        _updates.Add(x =>
        {
            var s = x.Setup;
            var paused = x.Kind == ViewKind.Paused;
            percent.Text = s is null ? "0 %" : $"{s.Percent} %";
            speed.Text = paused ? "–" : _t.Speed(s?.Speed);
            left.Text = paused ? "–" : s?.Percent >= 100 ? _t.Done : _t.Minutes(s?.Left);
            Progress(bar, (s?.Percent ?? 0) / 100.0);
            now.Text = _details && s is not null ? _t.Now(s) : "";
            if (s is null) return;
            var parts = s.Parts;
            var done = new[] { parts.Libraries.Done >= parts.Libraries.Total, parts.Install.Done >= parts.Install.Total, parts.Models.Done >= parts.Models.Total };
            // loading the program parts comes first; installing them and loading the voices run at once
            var on = new[] { !done[0], done[0] && !done[1], done[0] && !done[2] };
            rows[0].Value.Text = done[0] ? _t.Gb(parts.Libraries.Total) : _t.Of(parts.Libraries.Done, parts.Libraries.Total);
            rows[1].Value.Text = on[1] ? _t.Pieces(parts.Install.Done, parts.Install.Total) : _t.PieceCount(parts.Install.Total);
            rows[2].Value.Text = on[2] ? _t.Of(parts.Models.Done, parts.Models.Total) : _t.Gb(parts.Models.Total);
            for (var i = 0; i < 3; i++)
            {
                AutomationProperties.SetName(rows[i].Value, _t.StepName(names[i], rows[i].Value.Text ?? "", done[i], on[i] && !paused));
                var state = done[i] ? 2 : on[i] && !paused ? 1 : 0;
                if (state == shown[i]) continue;
                shown[i] = state;
                var badge = rows[i].Badge;
                badge.Background = Ui.Brush(state == 2 ? Palette.TileOk : state == 1 ? Palette.Accent : p.Surface2);
                badge.BoxShadow = state == 2 ? Palette.RaisedOk : state == 1 ? Palette.RaisedAccentSmall : p.RaisedSmall;
                var inside = state == 2 ? Icons.Make(Glyph.Check, 17, Colors.White)
                    : Text((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 14, FontWeight.Bold, state == 1 ? Palette.OnAccent : p.Text2);
                inside.HorizontalAlignment = HorizontalAlignment.Center;
                badge.Child = inside;
            }
        });
    }

    private Control Pill(string text, bool ok)
    {
        var p = P;
        var color = ok ? p.Ok : p.AccentInk;
        return new Border
        {
            Height = 26, CornerRadius = new CornerRadius(13), Padding = new Thickness(11, 0), Background = Ui.Brush(ok ? p.OkSoft : p.AccentSoft),
            BorderBrush = Ui.Brush(Color.FromArgb(100, color.R, color.G, color.B)), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left,
            Child = Text(text, 12.5, FontWeight.SemiBold, color),
        };
    }

    private void WorkPage(StackPanel page, View v, Work work)
    {
        var p = P;
        var tag = v.Kind switch
        {
            ViewKind.Speaking => work.Chapter?.Translating == true ? _t.TagTranslating : _t.TagSpeaking, ViewKind.Ready => _t.TagReady, ViewKind.Paused => _t.TagPaused,
            ViewKind.Offline => _t.TagOffline, ViewKind.Problem => _t.TagProblem, _ => _t.TagWaiting,
        };
        var time = Muted("");
        var top = Row(10, 0, Pill(tag, v.Kind is ViewKind.Speaking or ViewKind.Ready), time);
        var first = Stack(14, top);
        var action = v.Kind switch
        {
            ViewKind.Speaking or ViewKind.Waiting => Small(_t.PauseButton, () => Pressed?.Invoke(null), Icons.Make(Glyph.Pause, 18, p.Text)),
            ViewKind.Paused => Small(_t.ResumeButton, () => Pressed?.Invoke(null), Icons.Make(Icons.Play, 18, p.Text)),
            ViewKind.Game or ViewKind.Offline => Small(v.Button, () => Pressed?.Invoke(null)),
            _ => null,
        };
        if (work.Chapter is { } chapter)
        {
            first.Children.Add(Head(chapter.Translating ? Glyph.Globe : Glyph.Microphone, _t.Title(chapter.Chapter, chapter.Own), chapter.Novel));
            var bar = Ui.Bar(p);
            first.Children.Add(bar);
            _updates.Add(x =>
            {
                if (x.Work?.Chapter is not { } c) return;
                Progress(bar, c.Total > 0 ? (double)c.Done / c.Total : 0);
                time.Text = c.Minutes is { } minutes && x.Kind is ViewKind.Speaking ? _t.MinutesLeft(minutes) : "";
            });
            first.Children.Add(Steps(chapter.Translation));
            first.Children.Add(NowBox());
        }
        else first.Children.Add(Head(v.Glyph, v.Heading, v.Sentence));
        first.Children.Add(HintBox());
        if (action is not null) first.Children.Add(Row(10, 1, action, new Border()));
        page.Children.Add(Ui.Plate(p, first));

        if (work.Next.Count > 0)
        {
            var list = Stack(14, Text(_t.Next, 15, FontWeight.Bold));
            foreach (var next in work.Next)
            {
                var title = _t.Title(next.Chapter, next.Own);
                var left = Math.Max(0, next.Total - next.Done);
                var amount = next.Step == "translating" ? next.Done > 0 ? _t.LinesOpen(left) : _t.LineCount(next.Total)
                    : next.Done > 0 ? _t.SentencesOpen(left) : _t.SentenceCount(next.Total);
                var words = Stack(0, Text(title, 15, FontWeight.SemiBold), Muted(next.Novel.Length > 0 ? $"{next.Novel} · {amount}" : amount));
                if (next is { Own: true, Id: { } id })
                {
                    var now = Small(_t.SpeakNow, () => SpeakNow?.Invoke(id), Icons.Make(Icons.Up, 18, p.Text));
                    AutomationProperties.SetName(now, _t.SpeakNowName(title));
                    list.Children.Add(Row(12, 0, words, now));
                }
                else list.Children.Add(words);
            }
            page.Children.Add(Ui.Plate(p, list));
        }

        var games = Ui.Switch(p, _t.GamesSwitch, work.Games);
        games.IsCheckedChanged += (_, _) =>
        {
            if (games.IsChecked != _view.Work?.Games) GamesFirst?.Invoke(games.IsChecked == true);
        };
        var start = Ui.Switch(p, _t.TrayAutostart, work.Autostart);
        start.IsCheckedChanged += (_, _) =>
        {
            if (start.IsChecked != _view.Work?.Autostart) Autostart?.Invoke(start.IsChecked == true);
        };
        _updates.Add(x =>
        {
            if (x.Work is not { } now) return;
            games.IsChecked = now.Games;
            start.IsChecked = now.Autostart;
        });
        var size = Muted("");
        _updates.Add(x =>
        {
            if (x.Work is { } now) size.Text = now.Bytes is { } bytes ? $"{now.Folder} · {Math.Round(bytes / 1e9):0} GB" : now.Folder;
        });
        var move = Small(_t.MoveButton, () => _ = PickAsync());
        var settings = Stack(14,
            Row(12, 0, Stack(0, Text(_t.GamesSwitch, 15, FontWeight.SemiBold), Muted(_t.GamesHint)), games),
            Row(12, 0, Text(_t.TrayAutostart, 15, FontWeight.SemiBold), start),
            Row(12, 0, Stack(0, Text(_t.Voices, 15, FontWeight.SemiBold), size), move));
        if (work.Notice.Length > 0) settings.Children.Add(Text(work.Notice, 13.5, FontWeight.SemiBold, p.Danger));
        page.Children.Add(Ui.Plate(p, settings));

        var open = Ui.Key(p, _t.OpenAppButton, true);
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        open.Click += (_, _) => OpenApp?.Invoke();
        _main = open;
        page.Children.Add(open);
    }

    // the steps of a chapter: voices, sentences, putting together; before them translating, for a chapter this PC translates
    private Control Steps(bool translation)
    {
        var p = P;
        var list = new StackPanel { Spacing = 12 };
        string[] names = translation ? [_t.StepTranslate, _t.StepVoices, _t.StepSentences, _t.StepMix] : [_t.StepVoices, _t.StepSentences, _t.StepMix];
        var first = translation ? 1 : 0;          // where the voices stand
        var rows = new (Border Badge, TextBlock Value)[names.Length];
        for (var i = 0; i < names.Length; i++)
        {
            var badge = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(11), VerticalAlignment = VerticalAlignment.Center };
            var value = Text("", 13.5, color: p.Text2, numbers: true);
            rows[i] = (badge, value);
            list.Children.Add(Row(12, 1, badge, Text(names[i], 15, FontWeight.SemiBold), value));
        }
        var shown = Enumerable.Repeat(-1, names.Length).ToArray();
        _updates.Add(x =>
        {
            if (x.Work?.Chapter is not { } c) return;
            var at = c.Translating ? 0 : first + (c.Step == "voices" ? 0 : c.Step == "mixing" ? 2 : 1);
            if (translation) rows[0].Value.Text = c.Translating ? _t.Lines(c.Done, c.Total) : "";
            rows[first].Value.Text = !c.Translating && c.VoicesTotal > 0 ? _t.Pieces(c.VoicesDone, c.VoicesTotal) : "";
            rows[first + 1].Value.Text = c.Translating ? "" : _t.Pieces(c.Done, c.Total);
            for (var i = 0; i < names.Length; i++)
            {
                var state = i < at ? 2 : i == at ? 1 : 0;
                AutomationProperties.SetName(rows[i].Value, _t.StepName(names[i], rows[i].Value.Text ?? "", state == 2, state == 1));
                if (state == shown[i]) continue;
                shown[i] = state;
                var badge = rows[i].Badge;
                badge.Background = Ui.Brush(state == 2 ? Palette.TileOk : state == 1 ? Palette.Accent : p.Surface2);
                badge.BoxShadow = state == 2 ? Palette.RaisedOk : state == 1 ? Palette.RaisedAccentSmall : p.RaisedSmall;
                badge.Child = state == 0 ? null : state == 2 ? Icons.Make(Glyph.Check, 17, Colors.White) : Icons.Make(Icons.Play, 15, Palette.OnAccent);
            }
        });
        return list;
    }

    // who speaks which sentence right now
    private Control NowBox()
    {
        var p = P;
        var who = Muted("");
        var said = Text("", 15);
        said.MaxLines = 4;
        said.TextTrimming = TextTrimming.CharacterEllipsis;
        var box = Ui.SetIn(p, new Border { Padding = new Thickness(14, 12), Child = Stack(3, who, said) }, p.Surface1);
        _updates.Add(x =>
        {
            var c = x.Work?.Chapter;
            box.IsVisible = c is { Step: "speaking", Text.Length: > 0 };
            if (!box.IsVisible) return;
            who.Text = _t.NowSentence(c!.Figure, c.Number);
            said.Text = c.Text;
        });
        return box;
    }

    // what takes long, in plain words
    private Control HintBox()
    {
        var p = P;
        var words = Text("", 15);
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        var box = Ui.SetIn(p, new Border { Padding = new Thickness(14, 12), Child = words }, p.Surface1);
        _updates.Add(x =>
        {
            words.Text = x.Work?.Hint ?? "";
            box.IsVisible = words.Text.Length > 0;
        });
        return box;
    }

    // the title bar in the tint of the draft (Windows 11; an older one keeps its own)
    private void PaintCaption()
    {
        if (OperatingSystem.IsWindows() && TryGetPlatformHandle() is { Handle: var window } && window != 0) Caption.Paint(window, P.Surface2, P.Text2);
    }

    /// <summary>For a picture: the focus as the keyboard gives it.</summary>
    public void FocusButton() => _main?.Focus(NavigationMethod.Tab);

    /// <summary>For a picture: the setup with "Details" open.</summary>
    public void ShowDetails()
    {
        _details = true;
        Redraw();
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
