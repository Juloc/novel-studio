using System.Net.Sockets;

namespace NovelStudio.Speaker;

/// <summary>What the controller needs from outside; the program gives the real ones, a test its own.</summary>
public sealed record Services(IProtector Protector, IMachine Machine, IProcesses Processes, Downloader Downloader, Sources Sources,
    Action<string> OpenBrowser, Action<bool> Autostart, Func<string, AppClient> Client, IScreen Screen)
{
    /// <summary>Makes the folder of the large part ready (on a drive: only this user may change it).</summary>
    public Action<string> PrepareFolder { get; init; } = folder => Directory.CreateDirectory(folder);
    /// <summary>The folders that may be chosen.</summary>
    public required FolderRules Folders { get; init; }
    /// <summary>The folder offered first.</summary>
    public Func<string?> Suggest { get; init; } = () => null;
    public Func<bool> AutostartOn { get; init; } = () => false;
    /// <summary>How often the window asks what is spoken.</summary>
    public TimeSpan NowEvery { get; init; } = TimeSpan.FromSeconds(10);
    /// <summary>How often it is asked with the window closed while something is worked on: the icon beside the clock shows it.</summary>
    public TimeSpan NowEveryClosed { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>How often the screen is looked at.</summary>
    public TimeSpan ScreenEvery { get; init; } = TimeSpan.FromSeconds(5);
    public TimeProvider Clock { get; init; } = TimeProvider.System;
    public Func<TimeSpan, CancellationToken, Task> Wait { get; init; } = Task.Delay;
    /// <summary>A worker folder of a test instead of the one the program carries.</summary>
    public string? WorkerFolder { get; init; }
}

/// <summary>
/// The program without its window: connect, setup, worker, reports and updates. Every change is a <see cref="View"/>.
/// The methods are safe to call from the window's thread.
/// </summary>
public sealed class Controller
{
    private readonly Folders _base;
    private readonly Services _services;
    private readonly Texts _texts;
    private readonly Log _log;
    private readonly KeyStore _keys;
    private readonly string _computer, _version, _ownFile;
    private readonly object _lock = new();
    private CancellationTokenSource _run = new();
    private Task _task = Task.CompletedTask;
    private AppClient? _client;
    private SetupProgress? _setup;
    private readonly SetupMeter _meter;
    private volatile bool _speaking, _visible, _working, _askNow;
    private NowState? _now;
    private WorkerEvent? _event;
    private long? _bytes;
    private string _notice = "";
    private readonly GameGate _gate;

    public Controller(Folders folders, Services services, Texts texts, Log log, string computer, string version, string ownFile)
    {
        (_base, _services, _texts, _log, _computer, _version, _ownFile) = (folders, services, texts, log, computer, version, ownFile);
        _gate = new GameGate(services.Clock);
        _meter = new SetupMeter(services.Clock);
        _keys = new KeyStore(folders.KeyFile, services.Protector);
        Settings = Settings.Load(folders.SettingsFile);
        Current = View.Of(texts, ViewKind.Starting);
    }

    public Settings Settings { get; }
    /// <summary>The folders, the large part where it was chosen.</summary>
    public Folders Folders => Settings.Large is { } large ? _base with { Large = large, Trusted = Settings.MadeFolder is null } : _base;
    /// <summary>Whether the window is looked at: then it is asked more often what is spoken.</summary>
    public bool Visible { set => _visible = value; }
    public View Current { get; private set; }
    public bool Connected => _keys.Read() is not null;
    /// <summary>Told after every change, on any thread.</summary>
    public event Action<View>? Changed;
    /// <summary>Another version is in place: the program ends and starts again.</summary>
    public event Action? Updated;

    private void Show(View view)
    {
        lock (_lock)
        {
            if (view == Current) return;
            Current = view;
        }
        _speaking = view.Kind == ViewKind.Speaking;
        var working = view.Kind is ViewKind.Speaking or ViewKind.Waiting;
        if (working && !_working) _askNow = true;
        _working = working;
        Changed?.Invoke(view);
    }

    private void Save() => Settings.Save(Folders.SettingsFile);

    /// <summary>The address from the name of the download: another app than before means connecting anew.</summary>
    public void UseAddress(string? address)
    {
        if (address is null || address == Settings.Address) return;
        _keys.Forget();
        Settings.Address = address;
        Save();
    }

    /// <summary>Ends a move of the voices that was broken off.</summary>
    public void RecoverMove()
    {
        try { FolderMove.Recover(Settings, Folders.SettingsFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log.Write($"a move could not be ended: {e.GetType().Name}: {e.Message}"); }
    }

    public void Start()
    {
        RecoverMove();
        if (Settings.Address is null) Show(View.Of(_texts, ViewKind.Address));
        else if (_keys.Read() is not { } key) Show(StartView());
        else if (Settings.Paused) ShowPaused(key);
        else if (Settings.Large is null) ChooseFolder(key);
        else if (DriveGone()) Begin(ct => UpdatesAsync(key, ct), View.DriveGone(_texts, DriveName(Settings.Large)));
        else Work(key);
    }

    private View StartView(string? sentence = null) => View.Of(_texts, ViewKind.Start, sentence) with { Address = Settings.Address };

    private static string DriveName(string folder) => (Path.GetPathRoot(folder) ?? folder).TrimEnd('\\', '/');

    private bool DriveGone() => !Directory.Exists(Path.GetPathRoot(Settings.Large)) || (Settings.SetUp && !Directory.Exists(Settings.Large));

    private View FolderView(FolderPlan? plan) => View.Of(_texts, ViewKind.Folder) with { Plan = plan };

    private void ChooseFolder(string key) =>
        Begin(ct => UpdatesAsync(key, ct), FolderView(_services.Suggest() is { } folder ? _services.Folders.Plan(folder) : null));

    /// <summary>A folder from the folder dialog: on the folder screen it is shown with its room, later it is where the voices move to.</summary>
    public void PickFolder(string folder)
    {
        if (Current.Kind == ViewKind.Folder) Show(FolderView(_services.Folders.Plan(folder)));
        else if (Current.Work is not null) Move(folder);
    }

    // paused: what the setup has stays on the screen, or the working view
    private void ShowPaused(string key)
    {
        Begin(async ct =>
        {
            (_event, _askNow) = (null, true);
            var reporter = new Reporter(_services.Clock);
            if (Settings.Large is not null && !DriveGone())
            {
                try
                {
                    var workerFolder = _services.WorkerFolder ?? WorkerFiles.Write(Folders, _version);
                    var setup = NewSetup(workerFolder);
                    if (!setup.Done)
                    {
                        var at = _setup ?? setup.Snapshot();
                        Show(View.Of(_texts, ViewKind.Paused, _texts.SetupPausedSentence) with { Setup = at });
                        // the app has the speed of the last report: without a new one its page would go on showing it
                        reporter.Set(new Report("paused", at.Step, at.Done, at.Total, Setup: at with { Speed = null, Left = null }));
                    }
                    else
                    {
                        Show(Working(ViewKind.Paused));
                        reporter.Set(new Report("paused"));
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { _log.Write($"paused: {e.GetType().Name}"); }
            }
            await Task.WhenAll(ReportAsync(key, Client(Settings.Address!), reporter, ct), UpdatesAsync(key, ct), NowBesideAsync(key, Client(Settings.Address!), ct));
        }, View.Of(_texts, ViewKind.Paused));
    }

    /// <summary>The main button.</summary>
    public void Press(string? typed = null)
    {
        switch (Current.Action)
        {
            case ViewAction.SubmitAddress:
                if (Address.Parse(typed) is not { } address) { Show(View.Of(_texts, ViewKind.Address, _texts.AddressWrong) with { Address = typed }); break; }
                UseAddress(address);
                Start();
                break;
            case ViewAction.Connect: Connect(); break;
            case ViewAction.Cancel: Cancel(); Show(StartView()); break;
            case ViewAction.Pause: Pause(); break;
            case ViewAction.Resume:
            case ViewAction.Retry: Resume(); break;
            case ViewAction.GoOnAnyway: _gate.GoOnAnyway(); break;
            case ViewAction.UseFolder:
                if (Current.Plan is not { Ok: true } plan) break;
                plan = _services.Folders.Plan(plan.Path);       // it may have changed since
                if (!plan.Ok) { Show(FolderView(plan)); break; }
                (Settings.Large, Settings.MadeFolder, Settings.SetUp) = (plan.Path, plan.Made, false);
                Save();
                _meter.Reset();
                _setup = null;
                Start();
                break;
            case ViewAction.Open: OpenApp(); break;
        }
    }

    public void OpenApp()
    {
        if (Settings.Address is { } open) _services.OpenBrowser(open);
    }

    /// <summary>Back to the field, before connecting.</summary>
    public void ChangeAddress()
    {
        if (Current.Kind == ViewKind.Start) Show(View.Of(_texts, ViewKind.Address) with { Address = Settings.Address });
    }

    public void SetGamesFirst(bool on)
    {
        Settings.GamesFirst = on;
        Save();
        Refresh();
    }

    public void SetAutostart(bool on)
    {
        _services.Autostart(on);
        Refresh();
    }

    private void Move(string chosen)
    {
        if (_keys.Read() is not { } key || Settings.Large is not { } from) return;
        var same = FolderMove.SameDrive(from, chosen);
        var plan = _services.Folders.Plan(chosen, same ? 0 : FolderMove.Size(from) + 1_000_000_000, from);
        if (!plan.Ok)
        {
            _notice = _texts.Refusal(plan.Refusal, DriveName(plan.Path));
            Refresh();
            return;
        }
        if (string.Equals(Path.GetFullPath(plan.Path), Path.GetFullPath(from), StringComparison.OrdinalIgnoreCase)) return;
        _notice = "";
        Begin(async ct =>
        {
            try
            {
                FolderRules.Claim(plan.Path, false, plan.Made, _services.PrepareFolder);
                var percent = -1;
                await Task.Run(() => FolderMove.RunAsync(Settings, Folders.SettingsFile, from, plan.Path, plan.Made, FolderMove.SameDrive(from, plan.Path), (done, total) =>
                {
                    var now = total > 0 ? (int)(100 * done / total) : 0;
                    if (now != percent) Show(View.Of(_texts, ViewKind.Moving) with { Fraction = (percent = now) / 100.0 });
                }, ct), ct);
                _log.Write("the voices moved");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log.Write($"move: {e.GetType().Name}: {e.Message}");
                _notice = _texts.MoveFailed;
            }
            _bytes = null;
            if (!ct.IsCancellationRequested) Start();
        }, View.Of(_texts, ViewKind.Moving));
    }

    public void Connect()
    {
        var address = Settings.Address!;
        Begin(async ct =>
        {
            var client = Client(address);
            var (listener, port) = ConnectFlow.Listen(Settings.Port);
            if (Settings.Port != port)
            {
                Settings.Port = port;
                Save();
            }
            var (result, key) = await new ConnectFlow(client, _texts, _log).RunAsync(listener, _computer, _services.OpenBrowser, ct);
            if (result != ConnectResult.Connected)
            {
                _log.Write($"connect: {result}");
                Show(StartView(result switch { ConnectResult.Denied => _texts.DeniedSentence, ConnectResult.TimedOut => _texts.TimedOutSentence, _ => _texts.FailedSentence }));
                return;
            }
            _keys.Write(key!);
            Settings.Paused = false;
            Save();
            _log.Write("connected");
            Start();
        }, View.Of(_texts, ViewKind.Browser));
    }

    public void Resume()
    {
        Settings.Paused = false;
        Save();
        Start();
    }

    public void Pause()
    {
        if (_keys.Read() is not { } key) return;
        Settings.Paused = true;
        Save();
        ShowPaused(key);
    }

    /// <summary>Takes the key back at the app and forgets it.</summary>
    public async Task DisconnectAsync()
    {
        var key = _keys.Read();
        await StopAsync();
        _keys.Forget();
        if (Settings.Large is not null && DriveGone())
        {
            Settings.Large = null;       // the drive is not there: the next connect asks for a folder again
            Save();
        }
        _meter.Reset();
        _setup = null;
        if (key is not null && Settings.Address is { } address)
        {
            try
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await Client(address).UnlinkAsync(key, limit.Token);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { _log.Write("disconnect: the app could not be told"); }
        }
        Show(StartView());
    }

    /// <summary>Ends what runs (the worker with it) and waits for it.</summary>
    public async Task StopAsync()
    {
        Task task;
        lock (_lock)
        {
            _run.Cancel();
            task = _task;
        }
        await task;
    }

    private void Cancel()
    {
        lock (_lock) _run.Cancel();
    }

    private AppClient Client(string address)
    {
        lock (_lock)
        {
            if (_client?.Origin != address) _client = _services.Client(address);
            return _client;
        }
    }

    // what ran before is ended and waited for, then the new work begins
    private void Begin(Func<CancellationToken, Task> work, View view)
    {
        lock (_lock)
        {
            _run.Cancel();
            var previous = _task;
            var run = _run = new CancellationTokenSource();
            _task = Task.Run(async () =>
            {
                try { await previous; }
                catch (Exception) { /* it was logged where it happened */ }
                if (run.IsCancellationRequested) return;
                try { await work(run.Token); }
                catch (OperationCanceledException) when (run.IsCancellationRequested) { }
                catch (RefusedException) { Refused(); }
                catch (Exception e)
                {
                    _log.Write($"{e.GetType().Name}: {e.Message}");
                    Show(View.Problem(_texts, ProblemException.InstallFailed));
                }
            });
        }
        Show(view);
    }

    // 401: nothing is asked any more; the window asks to connect again
    private void Refused()
    {
        _log.Write("the app does not accept the key any more");
        _keys.Forget();
        Show(StartView(_texts.RefusedSentence));
    }

    private Setup NewSetup(string workerFolder) =>
        new(Folders, workerFolder, _services.Machine, _services.Processes, _services.Downloader, _services.Sources, _log, _meter, _services.Clock);

    private Work MakeWork()
    {
        Speaking? chapter = null;
        if (_now?.Current is { } c)
            chapter = new Speaking(c.Novel, c.Chapter, c.Done, c.Total, c.Left is { } left ? (int)Math.Max(1, (left + 59) / 60) : null)
            {
                Own = c.Own, Step = c.Step, Translation = c.Translation, VoicesDone = c.VoicesDone, VoicesTotal = c.VoicesTotal, Figure = c.Figure, Text = c.Text, Number = c.Number,
            };
        var loading = _event?.Loading == true;
        var hint = loading ? _texts.LoadingModel
            : _event is { State: "waiting", Free: { } free, Need: { } need } ? _texts.MemoryShort(free, need) : "";
        return new Work(chapter, _now?.Next ?? [], Folders.Large, _bytes, Settings.GamesFirst, _services.AutostartOn(), _notice) { Loading = loading, Hint = hint };
    }

    private View Working(ViewKind kind) => View.Of(_texts, kind) with { Work = MakeWork() };

    private void Refresh()
    {
        View view;
        lock (_lock) view = Current;
        if (view.Work is not null) Show(view with { Work = MakeWork() });
    }

    private void Work(string key)
    {
        _log.Secret(key);
        var address = Settings.Address!;
        Begin(async ct =>
        {
            using var all = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var client = Client(address);
            var reporter = new Reporter(_services.Clock);
            // whichever of them ends with an exception ends the others
            Task[] tasks = [SpeakAsync(key, client, reporter, all.Token), ReportAsync(key, client, reporter, all.Token), UpdatesAsync(key, all.Token), NowAsync(key, client, all.Token)];
            try { await await Task.WhenAny(tasks[0], tasks[1], tasks[3]); }
            finally
            {
                all.Cancel();
                try { await Task.WhenAll(tasks); }
                catch (Exception) { /* the first one counts, it was thrown above */ }
            }
        }, View.Of(_texts, ViewKind.Starting));
    }

    // what is spoken: often while somebody looks, else seldom and only while something is worked on; a title is shown, never written down
    private async Task NowAsync(string key, AppClient client, CancellationToken ct)
    {
        var asked = DateTimeOffset.MinValue;
        while (true)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(1000, _services.NowEvery.TotalMilliseconds)), ct);
            View view;
            lock (_lock) view = Current;
            if (view.Work is null) continue;
            TimeSpan? every = _visible ? _services.NowEvery : _working ? _services.NowEveryClosed : null;
            if (!_askNow && (every is null || _services.Clock.GetUtcNow() - asked < every)) continue;
            _askNow = false;
            asked = _services.Clock.GetUtcNow();
            try
            {
                _now = await client.NowAsync(key, ct);
                Refresh();
            }
            catch (HttpRequestException) { /* the next round asks again */ }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        }
    }

    // beside work that goes on for ever, a key that is taken back has to end it
    private async Task NowBesideAsync(string key, AppClient client, CancellationToken ct)
    {
        try { await NowAsync(key, client, ct); }
        catch (RefusedException) { Refused(); Cancel(); }
    }

    /// <summary>"Speak this now": the chapter goes to the front, and the list is read again at once.</summary>
    public async Task SpeakNowAsync(Guid chapter)
    {
        if (_keys.Read() is not { } key || Settings.Address is not { } address) return;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var client = Client(address);
            if (!await client.FirstAsync(key, chapter, limit.Token)) _log.Write("speak next: the app said no");
            _now = await client.NowAsync(key, limit.Token);
            Refresh();
        }
        catch (RefusedException) { Refused(); Cancel(); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { _log.Write($"speak next: {e.GetType().Name}"); }
    }

    private async Task SpeakAsync(string key, AppClient client, Reporter reporter, CancellationToken ct)
    {
        try
        {
            FolderRules.Claim(Folders.Large, Folders.Trusted, Settings.MadeFolder ?? false, _services.PrepareFolder);
            var workerFolder = _services.WorkerFolder ?? WorkerFiles.Write(Folders, _version);
            var setup = NewSetup(workerFolder);
            if (!setup.Done)
            {
                reporter.Set(new Report("setup"));
                Show(View.Of(_texts, ViewKind.Setup) with { Setup = _setup });
                await setup.RunAsync(p =>
                {
                    _setup = p;
                    reporter.Set(new Report("setup", p.Step, p.Done, p.Total, Setup: p));
                    Show(View.Of(_texts, ViewKind.Setup) with { Setup = p });
                }, ct);
            }
            setup.WritePaths();
            _setup = null;
            if (!Settings.SetUp)
            {
                Settings.SetUp = true;
                Save();
            }
            if (!Settings.AutostartSet)
            {
                _services.Autostart(true);
                Settings.AutostartSet = true;
                Save();
            }
            reporter.Set(null);
            _bytes = await Task.Run(() => FolderMove.Size(Folders.Large), ct);
            await RunBesideGamesAsync(Worker(setup, workerFolder, key, address: client.Origin), reporter, ct);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            _log.Write($"the folder cannot be used: {e.GetType().Name}: {e.Message}");
            reporter.Set(new Report("problem", Code: ProblemException.InstallFailed));
            Show(View.Problem(_texts, ProblemException.InstallFailed));
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        }
        catch (ProblemException e)
        {
            _log.Write($"problem: {e.Message}");
            reporter.Set(new Report("problem", Code: e.Code));
            Show(View.Problem(_texts, e.Code, e.Message.Contains("Visual C++", StringComparison.Ordinal), DriveName(Folders.Large)));
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);        // the report goes on until somebody tries again
        }
    }

    // games go first: the worker runs only while nothing has the whole screen
    private async Task RunBesideGamesAsync(Command worker, Reporter reporter, CancellationToken ct)
    {
        while (true)
        {
            while (GameFirst())
            {
                reporter.Set(new Report("waiting"));
                _event = null;
                Show(Working(ViewKind.Game));
                await Task.Delay(_services.ScreenEvery, ct);
            }
            reporter.Set(null);
            _event = null;
            Show(View.Of(_texts, ViewKind.Starting));
            using var game = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var run = new Runner(_services.Processes, _log, _services.Clock, _services.Wait).RunAsync(worker, said =>
            {
                if (game.IsCancellationRequested) return;
                var kind = said.State switch { "working" => ViewKind.Speaking, "waiting" => ViewKind.Waiting, "offline" => ViewKind.Offline, _ => ViewKind.Ready };
                // with nothing to do no chapter is spoken; while it waits for memory or a model the one it has stays
                if (kind is not (ViewKind.Speaking or ViewKind.Waiting) && _now is { } now) _now = now with { Current = null };
                _event = said;
                Show(Working(kind));
            }, game.Token);
            while (!run.IsCompleted)
            {
                await Task.WhenAny(run, Task.Delay(_services.ScreenEvery, ct));
                ct.ThrowIfCancellationRequested();
                if (GameFirst())
                {
                    _log.Write("something fills the screen: the worker is ended, its task is given out again");
                    await game.CancelAsync();
                    break;
                }
            }
            try
            {
                await run;
                return;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { /* for the screen: again when it is free */ }
        }
    }

    // with the switch off no game stops anything
    private bool GameFirst() => _gate.Update(_services.Screen.Busy()) && Settings.GamesFirst;

    /// <summary>The worker as the contract starts it; the key only in its environment.</summary>
    private Command Worker(Setup setup, string workerFolder, string key, string address)
    {
        var name = WorkerName(_computer);
        return new Command(Path.Combine(Folders.Python, "python.exe"),
            [Path.Combine(workerFolder, "main.py"), "--events", "--name", name, "--models", Folders.Models, "--cache", Path.Combine(Folders.Cache, "sounds")],
            new Dictionary<string, string>
            {
                ["NOVEL_STUDIO_URL"] = address, ["NOVEL_STUDIO_KEY"] = key, ["NOVEL_STUDIO_VERSION"] = _version,
                ["HF_HUB_OFFLINE"] = "1", ["PYTHONUTF8"] = "1", ["PYTHONUNBUFFERED"] = "1",
            }, Folders.Large);
    }

    public static string WorkerName(string computer)
    {
        var name = new string(computer.ToLowerInvariant().Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').Take(60).ToArray());
        return name.Length > 0 ? name : "worker";
    }

    private async Task ReportAsync(string key, AppClient client, Reporter reporter, CancellationToken ct)
    {
        while (true)
        {
            if (reporter.Due() is { } r)
            {
                try { await client.StateAsync(key, WorkerName(_computer), _version, r.Phase, r.Step, r.Done, r.Total, r.Code, ct, r.Setup); }
                catch (HttpRequestException) { /* the next round says it again */ }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            }
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }

    private async Task UpdatesAsync(string key, CancellationToken ct)
    {
        var updater = new Updater(Client(Settings.Address!), Folders, _version, _ownFile, _log);
        while (true)
        {
            try
            {
                if (await updater.FetchAsync(key, ct))
                {
                    while (_speaking) await _services.Wait(TimeSpan.FromSeconds(10), ct);
                    updater.Apply();
                    _log.Write("a new version is in place");
                    Updated?.Invoke();
                    return;
                }
            }
            catch (RefusedException) { Refused(); Cancel(); return; }
            catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException || (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
                _log.Write($"update: {e.GetType().Name}");
            }
            await _services.Wait(TimeSpan.FromHours(6), ct);
        }
    }
}
