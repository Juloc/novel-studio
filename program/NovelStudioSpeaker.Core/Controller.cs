using System.Net.Sockets;

namespace NovelStudio.Speaker;

/// <summary>What the controller needs from outside; the program gives the real ones, a test its own.</summary>
public sealed record Services(IProtector Protector, IMachine Machine, IProcesses Processes, Downloader Downloader, Sources Sources,
    Action<string> OpenBrowser, Action<bool> Autostart, Func<string, AppClient> Client, IScreen Screen)
{
    /// <summary>Makes the folder of the large part ready (on a drive: only this user may change it).</summary>
    public Action<string> PrepareFolder { get; init; } = folder => Directory.CreateDirectory(folder);
    public Func<string, string, string> LargeFolder { get; init; } = Drives.LargeFolder;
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
    private double? _setupFraction;
    private volatile bool _speaking;
    private readonly GameGate _gate;

    public Controller(Folders folders, Services services, Texts texts, Log log, string computer, string version, string ownFile)
    {
        (_base, _services, _texts, _log, _computer, _version, _ownFile) = (folders, services, texts, log, computer, version, ownFile);
        _gate = new GameGate(services.Clock);
        _keys = new KeyStore(folders.KeyFile, services.Protector);
        Settings = Settings.Load(folders.SettingsFile);
        Current = View.Of(texts, ViewKind.Starting);
    }

    public Settings Settings { get; }
    /// <summary>The folders, the large part where it was chosen.</summary>
    public Folders Folders => Settings.Large is { } large ? _base with { Large = large } : _base;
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

    public void Start()
    {
        if (Settings.Address is null) Show(View.Of(_texts, ViewKind.Address));
        else if (_keys.Read() is not { } key) Show(View.Of(_texts, ViewKind.Start));
        else if (Settings.Paused) Begin(ct => UpdatesAsync(key, ct), View.Of(_texts, ViewKind.Paused));
        else if (Settings.Large is null) ChooseDrive(key);
        else if (DriveGone()) Begin(ct => UpdatesAsync(key, ct), View.DriveGone(_texts, DriveName(Settings.Large)));
        else Work(key);
    }

    private static string DriveName(string folder) => (Path.GetPathRoot(folder) ?? folder).TrimEnd('\\', '/');

    private bool DriveGone() => !Directory.Exists(Path.GetPathRoot(Settings.Large)) || (Settings.SetUp && !Directory.Exists(Settings.Large));

    private void ChooseDrive(string key)
    {
        var (items, chosen) = Drives.Offer(_texts, _services.Machine.Drives());
        Begin(ct => UpdatesAsync(key, ct), View.Of(_texts, ViewKind.Drive) with { Drives = items, Chosen = chosen });
    }

    /// <summary>The one button.</summary>
    public void Press(string? typed = null)
    {
        switch (Current.Action)
        {
            case ViewAction.SubmitAddress:
                if (Address.Parse(typed) is not { } address) { Show(View.Of(_texts, ViewKind.Address, sentence: _texts.AddressWrong)); break; }
                Settings.Address = address;
                Save();
                Start();
                break;
            case ViewAction.Connect: Connect(); break;
            case ViewAction.Cancel: Cancel(); Show(View.Of(_texts, ViewKind.Start)); break;
            case ViewAction.Pause: Pause(); break;
            case ViewAction.Resume:
            case ViewAction.Retry: Resume(); break;
            case ViewAction.GoOnAnyway: _gate.GoOnAnyway(); break;
            case ViewAction.ChooseDrive:
                if (Current.Drives?.Any(d => d.Selectable && d.Root == typed) != true) break;       // nothing with enough room
                Settings.Large = _services.LargeFolder(_base.Data, typed!);
                Settings.SetUp = false;
                Save();
                Start();
                break;
            case ViewAction.Open: if (Settings.Address is { } open) _services.OpenBrowser(open); break;
        }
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
                Show(View.Of(_texts, ViewKind.Start, sentence: result switch { ConnectResult.Denied => _texts.DeniedSentence, ConnectResult.TimedOut => _texts.TimedOutSentence, _ => _texts.FailedSentence }));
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
        Begin(ct => UpdatesAsync(key, ct), View.Of(_texts, ViewKind.Paused, _setupFraction));
    }

    /// <summary>Takes the key back at the app and forgets it.</summary>
    public async Task DisconnectAsync()
    {
        var key = _keys.Read();
        await StopAsync();
        _keys.Forget();
        if (Settings.Large is not null && DriveGone())
        {
            Settings.Large = null;       // the drive is not there: the next connect asks for one again
            Save();
        }
        if (key is not null && Settings.Address is { } address)
        {
            try
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await Client(address).UnlinkAsync(key, limit.Token);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { _log.Write("disconnect: the app could not be told"); }
        }
        Show(View.Of(_texts, ViewKind.Start));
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
        Show(View.Of(_texts, ViewKind.Start, sentence: _texts.RefusedSentence));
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
            // whichever of the three ends with an exception ends the others
            Task[] tasks = [SpeakAsync(key, client, reporter, all.Token), ReportAsync(key, client, reporter, all.Token), UpdatesAsync(key, all.Token)];
            try { await await Task.WhenAny(tasks[0], tasks[1]); }
            finally
            {
                all.Cancel();
                try { await Task.WhenAll(tasks); }
                catch (Exception) { /* the first one counts, it was thrown above */ }
            }
        }, View.Of(_texts, ViewKind.Starting));
    }

    private async Task SpeakAsync(string key, AppClient client, Reporter reporter, CancellationToken ct)
    {
        try
        {
            _services.PrepareFolder(Folders.Large);
            var workerFolder = _services.WorkerFolder ?? WorkerFiles.Write(Folders, _version);
            var setup = new Setup(Folders, workerFolder, _services.Machine, _services.Processes, _services.Downloader, _services.Sources, _log);
            if (!setup.Done)
            {
                reporter.Set(new Report("setup"));
                Show(View.Of(_texts, ViewKind.Setup));
                await setup.RunAsync(p =>
                {
                    _setupFraction = p.Percent / 100.0;
                    reporter.Set(new Report("setup", p.Step, p.Done, p.Total, Setup: p));
                    var parts = p.Parts;
                    var remaining = parts.Libraries.Total - parts.Libraries.Done + parts.Models.Total - parts.Models.Done;
                    Show(View.Of(_texts, ViewKind.Setup, _setupFraction, p.Installing ? _texts.InstallSentence : _texts.SetupSentence(_setupFraction.Value, remaining)));
                }, ct);
            }
            setup.WritePaths();
            _setupFraction = null;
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
            while (_gate.Update(_services.Screen.Busy()))
            {
                reporter.Set(new Report("waiting"));
                Show(View.Of(_texts, ViewKind.Game));
                await Task.Delay(_services.ScreenEvery, ct);
            }
            reporter.Set(null);
            Show(View.Of(_texts, ViewKind.Starting));
            using var game = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var run = new Runner(_services.Processes, _log, _services.Clock, _services.Wait).RunAsync(worker, said =>
            {
                if (game.IsCancellationRequested) return;
                Show(View.Of(_texts, said switch { "working" => ViewKind.Speaking, "waiting" => ViewKind.Waiting, "offline" => ViewKind.Offline, _ => ViewKind.Ready }));
            }, game.Token);
            while (!run.IsCompleted)
            {
                await Task.WhenAny(run, Task.Delay(_services.ScreenEvery, ct));
                ct.ThrowIfCancellationRequested();
                if (_gate.Update(_services.Screen.Busy()))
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
