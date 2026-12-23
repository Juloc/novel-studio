using System.IO.Compression;

namespace NovelStudio.Speaker.Tests;

/// <summary>The whole way without a window: connect, setup, the worker's events, pause, a key that is taken back.</summary>
public class ControllerTests : IDisposable
{
    private readonly Temp _temp = new();
    private readonly HttpClient _http = Downloader.Client();
    private readonly HttpClient _browser = new();
    private readonly FakeServer _app;
    private readonly List<ViewKind> _seen = [];
    private readonly TaskCompletionSource _worker = new();
    // made once: a zip carries the time, and its hash is compared
    private readonly byte[] _python = Zip("python.exe");
    private Action<string>? _say;
    private Command? _workerCommand;
    private int _state = 204;
    private string _now = """{"current":null,"next":[]}""";
    private bool _autostart, _missing;
    private readonly FakeScreen _screen = new();
    private readonly FakeMachine _machine = new();
    private readonly Clock _clock = new();
    private int _starts, _ends;

    public ControllerTests()
    {
        _app = new FakeServer(a => a.Path switch
        {
            "/api/connect/token" => Answer.Json("""{"key":"cak_thekeythekeythekey"}"""),
            "/api/connect/me" => new Answer(204),
            "/api/worker/v1/state" => new Answer(_state),
            "/api/worker/v1/now" => Answer.Json(_now),
            "/api/worker/v1/first" => new Answer(204),
            "/python.zip" or "/pip.whl" => _missing ? new Answer(404) : new Answer(200, _python),
            _ => new Answer(404),
        });
    }

    public void Dispose()
    {
        _app.Dispose();
        _http.Dispose();
        _browser.Dispose();
        _temp.Dispose();
    }

    private static byte[] Zip(string name)
    {
        using var into = new MemoryStream();
        using (var zip = new ZipArchive(into, ZipArchiveMode.Create, true)) zip.CreateEntry(name);
        return into.ToArray();
    }

    /// <summary>A PC that is connected and whose drive is chosen.</summary>
    private Controller Connected(Action<Settings>? change = null)
    {
        var settings = new Settings { Address = _app.Url, Large = _temp.Folders.Data };
        change?.Invoke(settings);
        settings.Save(_temp.Folders.SettingsFile);
        new KeyStore(_temp.Folders.KeyFile, new Scrambled()).Write("cak_thekeythekeythekey");
        return Make();
    }

    private Controller Make(bool write = true)
    {
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(_python));
        var processes = new FakeProcesses(async (command, line, ct) =>
        {
            if (!command.Arguments.Contains("--events")) return 0;
            _workerCommand = command;
            _say = line;
            Interlocked.Increment(ref _starts);
            line("{\"state\":\"ready\"}");
            _worker.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, ct); }
            finally { Interlocked.Increment(ref _ends); }
            return 0;
        });
        // the files of the embedded lock are not fetched: the step counts as done
        if (write) Assert.False(new Setup(_temp.Folders, WorkerFiles.Write(_temp.Folders, "1.0"), new FakeMachine(), processes, new Downloader(_http), Sources.Public, new Log(_temp.Path)).Done);
        var services = new Services(new Scrambled(), _machine, processes, new Downloader(_http, (_, _) => Task.CompletedTask),
            new Sources(new(_app.Url + "/python.zip", _python.Length, sha), new(_app.Url + "/pip.whl", _python.Length, sha)),
            url => { if (url.Contains("/settings/worker/connect", StringComparison.Ordinal)) _ = AllowAsync(url); },
            on => _autostart = on, address => new AppClient(address), _screen)
        {
            Folders = Rules(),
            Suggest = () => Path.Combine(_temp.Path, "stimmen"),
            AutostartOn = () => _autostart,
            NowEvery = TimeSpan.FromMilliseconds(20),
            NowEveryClosed = TimeSpan.FromMilliseconds(40),
            ScreenEvery = TimeSpan.FromMilliseconds(20),
        } with { Clock = _clock };
        var controller = new Controller(_temp.Folders, services, new Texts(true), new Log(_temp.Folders.Logs), "My PC!", "1.0", Path.Combine(_temp.Path, "none.exe"));
        controller.Changed += v => { lock (_seen) _seen.Add(v.Kind); };
        return controller;
    }

    // every drive is fixed; Q: has 10 GB
    private FolderRules Rules() => new(root => root.StartsWith('Q') ? (true, 10L << 30, 20L << 30) : (true, _machine.Free, 500L << 30), [Path.Combine(_temp.Path, "windows")], []);

    private async Task AllowAsync(string url)
    {
        var query = new Uri(url).Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        await _browser.GetAsync($"{query["return"]}?code=abc&state={query["state"]}&iss={Uri.EscapeDataString(_app.Url)}");
    }

    private void SkipDownloads(string? large = null)
    {
        var folders = large is null ? _temp.Folders : _temp.Folders with { Large = large };
        var workers = WorkerFiles.Write(_temp.Folders, "1.0");
        if (large is not null)
        {
            Directory.CreateDirectory(large);
            File.WriteAllText(Path.Combine(large, FolderRules.MarkerName), "made");
        }
        Directory.CreateDirectory(folders.Python);
        File.WriteAllText(Path.Combine(folders.Python, "python.exe"), "");
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(_python));
        File.WriteAllText(Path.Combine(folders.Python, ".python"), sha + sha);
        static string Print(string file) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
        File.WriteAllText(Path.Combine(folders.Python, ".libraries"), Print(Path.Combine(workers, "requirements.lock")));
        Directory.CreateDirectory(folders.Models);
        // what 0.1.0-dev.3 wrote: the hash of its fetch.py
        File.WriteAllText(Path.Combine(folders.Models, ".fetched"), "77b48e383b1f91f31d3f7c73ba365424892778b6d6ba78d1db429809e7cebc48");
    }

    [Fact]
    public void The_address_of_the_download_on_a_PC_that_has_nothing_yet()
    {
        var controller = Make(write: false);
        controller.UseAddress(_app.Url);
        controller.Start();
        Assert.Equal(ViewKind.Start, controller.Current.Kind);
        _temp.Folders.RemoveData();
    }

    [Fact]
    public async Task From_the_address_to_speaking_pause_and_disconnect()
    {
        var controller = Make();
        SkipDownloads(Path.Combine(_temp.Path, "stimmen"));
        controller.Start();
        Assert.Equal(ViewKind.Address, controller.Current.Kind);
        controller.Press("http://studio.example.com");
        Assert.Equal(ViewKind.Address, controller.Current.Kind);
        controller.Press(_app.Url);
        Assert.Equal(ViewKind.Start, controller.Current.Kind);
        controller.Press();
        await Wait.For(() => controller.Current.Kind == ViewKind.Folder);
        Assert.Equal(0, _starts);
        Assert.Equal(Path.Combine(_temp.Path, "stimmen"), controller.Current.Plan!.Path);
        controller.PickFolder(Path.Combine(_temp.Path, "windows"));
        Assert.Equal(FolderRefusal.SystemFolder, controller.Current.Plan!.Refusal);
        controller.Press();       // refused: nothing happens
        Assert.Equal(ViewKind.Folder, controller.Current.Kind);
        Assert.Null(controller.Settings.Large);
        controller.PickFolder(_temp.Folders.Data);       // it holds other things: a folder of our own inside
        Assert.Equal(Path.Combine(_temp.Folders.Data, FolderRules.Name), controller.Current.Plan!.Path);
        controller.PickFolder(Path.Combine(_temp.Path, "stimmen"));
        // the downloads are done, in that folder
        controller.Press();
        await _worker.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await Wait.For(() => controller.Current.Kind == ViewKind.Ready);
        Assert.True(_autostart);
        Assert.Equal("cak_thekeythekeythekey", _workerCommand!.Environment["NOVEL_STUDIO_KEY"]);
        Assert.DoesNotContain(_workerCommand.Arguments, a => a.Contains("cak_", StringComparison.Ordinal));
        Assert.Contains("mypc", _workerCommand.Arguments);
        _say!("{\"state\":\"working\",\"kind\":\"clip\"}");
        Assert.Equal(ViewKind.Speaking, controller.Current.Kind);
        controller.Press();
        Assert.Equal(ViewKind.Paused, controller.Current.Kind);
        Assert.True(Settings.Load(_temp.Folders.SettingsFile).Paused);
        await controller.DisconnectAsync();
        Assert.Equal(ViewKind.Start, controller.Current.Kind);
        Assert.False(controller.Connected);
        Assert.Contains(_app.Asked, a => a.Method == "DELETE" && a.Path == "/api/connect/me");
        Assert.DoesNotContain("cak_", File.ReadAllText(Path.Combine(_temp.Folders.Logs, "speaker.log")));
    }

    [Fact]
    public async Task A_setup_that_fails_is_reported_and_a_401_asks_to_connect_again()
    {
        _state = 401;
        var controller = Connected();
        controller.Start();
        await Wait.For(() => controller.Current.Kind == ViewKind.Start);
        Assert.Contains("neu", controller.Current.Sentence, StringComparison.Ordinal);
        Assert.False(controller.Connected);
        await controller.StopAsync();
        Assert.Single(_app.Asked, a => a.Path == "/api/worker/v1/state");
    }

    [Fact]
    public async Task A_problem_of_the_setup_is_shown_and_told()
    {
        var controller = Connected();
        // nothing is there to download
        _missing = true;
        controller.Start();
        await Wait.For(() => controller.Current.Kind == ViewKind.Problem);
        await Wait.For(() => _app.Asked.Any(a => a.Path == "/api/worker/v1/state" && a.Body.Contains("download_failed", StringComparison.Ordinal)));
        await controller.StopAsync();
    }

    [Fact]
    public async Task A_paused_setup_is_told_without_speed_and_time()
    {
        var controller = Connected(s => s.Paused = true);
        controller.Start();
        await Wait.For(() => _app.Asked.Any(a => a.Path == "/api/worker/v1/state"));
        var said = _app.Asked.First(a => a.Path == "/api/worker/v1/state").Body;
        Assert.Contains("\"phase\":\"paused\"", said);
        Assert.Contains("\"percent\":", said);
        Assert.DoesNotContain("\"speed\"", said);
        Assert.DoesNotContain("\"left\"", said);
        await controller.StopAsync();
    }

    [Fact]
    public async Task Games_go_first_and_it_goes_on_a_minute_after()
    {
        var controller = Connected();
        SkipDownloads();
        controller.Start();
        await Wait.For(() => controller.Current.Kind == ViewKind.Ready);
        _screen.IsBusy = true;
        await Wait.For(() => controller.Current.Kind == ViewKind.Game);
        await Wait.For(() => _ends == 1);       // the worker is gone, and with it the models
        await Wait.For(() => _app.Asked.Any(a => a.Path == "/api/worker/v1/state" && a.Body.Contains("waiting", StringComparison.Ordinal)));
        _screen.IsBusy = false;
        await Task.Delay(200);
        Assert.Equal(1, _starts);       // not before the minute is over
        _clock.Add(GameGate.After);
        await Wait.For(() => _starts == 2);
        // "go on anyway" holds while this full screen lasts
        _screen.IsBusy = true;
        await Wait.For(() => controller.Current.Kind == ViewKind.Game);
        controller.Press();
        await Wait.For(() => _starts == 3);
        await Task.Delay(200);
        Assert.Equal(ViewKind.Ready, controller.Current.Kind);
        await controller.StopAsync();
        Assert.Equal(3, _ends);
    }

    [Fact]
    public async Task What_is_spoken_is_asked_with_the_window_closed_while_it_works_and_a_chapter_is_moved_to_the_front()
    {
        _now = """{"current":{"novel":"A secret title","chapter":"Kapitel 7","done":1,"total":4,"id":"00000000-0000-0000-0000-000000000007","own":true,"step":"speaking","text":"A secret sentence","number":2,"left":600},"next":[]}""";
        var controller = Connected();
        SkipDownloads();
        controller.Start();
        await Wait.For(() => controller.Current.Kind == ViewKind.Ready);
        await Task.Delay(200);
        Assert.DoesNotContain(_app.Asked, a => a.Path == "/api/worker/v1/now");       // nothing to do and nobody looks
        _say!("{\"state\":\"working\",\"kind\":\"speak\"}");
        await Wait.For(() => controller.Current.Work?.Chapter is { Chapter: "Kapitel 7", Minutes: 10 });
        _say!("{\"state\":\"working\",\"kind\":\"clip\",\"loading\":true}");
        Assert.Contains("Stimmenmodell", controller.Current.Work!.Hint);
        _say!("{\"state\":\"waiting\",\"free\":1.2,\"need\":5.3}");
        Assert.Equal((ViewKind.Waiting, "Kapitel 7"), (controller.Current.Kind, controller.Current.Work!.Chapter!.Chapter));
        Assert.Contains("1,2 GB", controller.Current.Work!.Hint);
        await controller.SpeakNowAsync(Guid.Parse("00000000-0000-0000-0000-000000000009"));
        Assert.Contains(_app.Asked, a => a.Path == "/api/worker/v1/first" && a.Body.Contains("000000000009", StringComparison.Ordinal));
        _say!("{\"state\":\"ready\"}");
        Assert.Null(controller.Current.Work!.Chapter);
        await controller.StopAsync();
        var log = Path.Combine(_temp.Folders.Logs, "speaker.log");
        if (File.Exists(log)) Assert.DoesNotContain("secret", File.ReadAllText(log));
    }

    [Fact]
    public async Task A_drive_that_is_missing_is_a_problem_and_nothing_is_loaded_anew()
    {
        var missing = OperatingSystem.IsWindows() ? "Q:\\NovelStudioSpeaker" : Path.Combine(_temp.Path, "unplugged");
        var controller = Connected(s => (s.Large, s.SetUp) = (missing, true));
        controller.Start();
        Assert.Equal(ViewKind.Problem, controller.Current.Kind);
        Assert.Equal(Glyph.Disk, controller.Current.Glyph);
        await Task.Delay(200);
        Assert.Equal(0, _starts);
        Assert.False(Directory.Exists(missing));
        await controller.DisconnectAsync();
        Assert.Null(Settings.Load(_temp.Folders.SettingsFile).Large);
    }
}

/// <summary>The real time plus what a test adds.</summary>
public sealed class Clock : TimeProvider
{
    private long _added;
    public void Add(TimeSpan time) => Interlocked.Add(ref _added, time.Ticks);
    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + TimeSpan.FromTicks(Interlocked.Read(ref _added));
}
