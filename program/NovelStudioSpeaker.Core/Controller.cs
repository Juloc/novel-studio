using System.Net.Sockets;

namespace NovelStudio.Speaker;

/// <summary>What the controller needs from outside; the program gives the real ones, a test its own.</summary>
public sealed record Services(IProtector Protector, IMachine Machine, IProcesses Processes, Downloader Downloader, Sources Sources,
    Action<string> OpenBrowser, Action<bool> Autostart, Func<string, AppClient> Client)
{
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
    private readonly Folders _folders;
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

    public Controller(Folders folders, Services services, Texts texts, Log log, string computer, string version, string ownFile)
    {
        (_folders, _services, _texts, _log, _computer, _version, _ownFile) = (folders, services, texts, log, computer, version, ownFile);
        _keys = new KeyStore(folders.KeyFile, services.Protector);
        Settings = Settings.Load(folders.SettingsFile);
        Current = View.Of(texts, ViewKind.Starting);
    }

    public Settings Settings { get; }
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

    private void Save() => Settings.Save(_folders.SettingsFile);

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
        else Work(key);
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
            Work(key!);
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
            var workerFolder = _services.WorkerFolder ?? WorkerFiles.Write(_folders, _version);
            var setup = new Setup(_folders, workerFolder, _services.Machine, _services.Processes, _services.Downloader, _services.Sources, _log);
            if (!setup.Done)
            {
                reporter.Set(new Report("setup"));
                Show(View.Of(_texts, ViewKind.Setup));
                await setup.RunAsync(p =>
                {
                    _setupFraction = (double)p.AllDone / p.AllTotal;
                    reporter.Set(new Report("setup", p.Step, p.Done, p.Total));
                    Show(View.Of(_texts, ViewKind.Setup, _setupFraction, p.Installing ? _texts.InstallSentence : _texts.SetupSentence(_setupFraction.Value, p.AllTotal - p.AllDone)));
                }, ct);
            }
            setup.WritePaths();
            _setupFraction = null;
            if (!Settings.AutostartSet)
            {
                _services.Autostart(true);
                Settings.AutostartSet = true;
                Save();
            }
            reporter.Set(null);
            await new Runner(_services.Processes, _log, _services.Clock, _services.Wait).RunAsync(Worker(setup, workerFolder, key, address: client.Origin), said => Show(View.Of(_texts, said switch
            {
                "working" => ViewKind.Speaking,
                "waiting" => ViewKind.Waiting,
                "offline" => ViewKind.Offline,
                _ => ViewKind.Ready,
            })), ct);
        }
        catch (ProblemException e)
        {
            _log.Write($"problem: {e.Message}");
            reporter.Set(new Report("problem", Code: e.Code));
            Show(View.Problem(_texts, e.Code, e.Message.Contains("Visual C++", StringComparison.Ordinal)));
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);        // the report goes on until somebody tries again
        }
    }

    /// <summary>The worker as the contract starts it; the key only in its environment.</summary>
    private Command Worker(Setup setup, string workerFolder, string key, string address)
    {
        var name = WorkerName(_computer);
        return new Command(Path.Combine(_folders.Python, "python.exe"),
            [Path.Combine(workerFolder, "main.py"), "--events", "--name", name, "--models", _folders.Models, "--cache", Path.Combine(_folders.Cache, "sounds")],
            new Dictionary<string, string>
            {
                ["NOVEL_STUDIO_URL"] = address, ["NOVEL_STUDIO_KEY"] = key, ["NOVEL_STUDIO_VERSION"] = _version,
                ["HF_HUB_OFFLINE"] = "1", ["PYTHONUTF8"] = "1", ["PYTHONUNBUFFERED"] = "1",
            }, _folders.Data);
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
                try { await client.StateAsync(key, WorkerName(_computer), _version, r.Phase, r.Step, r.Done, r.Total, r.Code, ct); }
                catch (HttpRequestException) { /* the next round says it again */ }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            }
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }

    private async Task UpdatesAsync(string key, CancellationToken ct)
    {
        var updater = new Updater(Client(Settings.Address!), _folders, _version, _ownFile, _log);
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
