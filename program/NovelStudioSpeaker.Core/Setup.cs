using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NovelStudio.Speaker;

public sealed record Downloadable(string Url, long Size, string Sha256);

/// <summary>Where Python and pip come from, with their hashes fixed here (python.org and PyPI).</summary>
public sealed record Sources(Downloadable Python, Downloadable Pip)
{
    public static readonly Sources Public = new(
        new("https://www.python.org/ftp/python/3.12.10/python-3.12.10-embed-amd64.zip", 11133606, "4acbed6dd1c744b0376e3b1cf57ce906f9dc9e95e68824584c8099a63025a3c3"),
        new("https://files.pythonhosted.org/packages/81/58/267b69da183283de67d6f1567dca30b7725f556a5a96451a096e426097e4/pip-26.3.1-py3-none-any.whl", 1951159, "5a08f47025d7d2502ca1434017098ba9ad26ab253cbfde8065aa4accc0d22afb"));
}

/// <summary>What the PC must have; the program asks the system, a test says so.</summary>
public interface IMachine
{
    /// <summary>Main memory of the largest NVIDIA card in MiB; 0 when there is none.</summary>
    Task<long> CardMemoryAsync(CancellationToken ct);
    long FreeBytes(string folder);
    /// <summary>The Visual C++ runtime the model libraries need.</summary>
    bool HasRuntime();
    /// <summary>The fixed drives that can be used.</summary>
    IReadOnlyList<Drive> Drives();
}

/// <summary>
/// Check, Python, libraries, models: each step knows whether it is done and goes on where it was. The libraries are installed while the
/// models are loaded; what fails or is cancelled on one side ends the other.
/// </summary>
public sealed class Setup(Folders folders, string workerFolder, IMachine machine, IProcesses processes, Downloader downloader, Sources sources, Log log, SetupMeter? meter = null, TimeProvider? clock = null)
{
    public const long ModelsBytes = 10_690_000_000, NeededBytes = 25_000_000_000, NeededCardMiB = 7600;
    // what 0.1.0-dev.3 wrote after the models were there: they are still right as long as the list of models is the same
    private const string Dev3Fetch = "77b48e383b1f91f31d3f7c73ba365424892778b6d6ba78d1db429809e7cebc48", Dev3Models = "8bd1259c5312644c54a9bbb83716e7b7d4627d0e1977a358ef811aa6c3d30c09";

    private Sources From => sources;
    private Downloader Loader => downloader;
    private Folders Where => folders;
    private readonly SetupMeter _meter = meter ?? new SetupMeter(TimeProvider.System);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private string Exe => Path.Combine(folders.Python, "python.exe");
    private string Wheels => Path.Combine(folders.Cache, "wheels");
    private string SitePackages => Path.Combine(folders.Python, "Lib", "site-packages");
    private string Marker(string name) => Path.Combine(folders.Python, name);

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));

    private static string Fingerprint(string file) => Sha(File.ReadAllBytes(file));

    private static bool Holds(string marker, string value) => File.Exists(marker) && File.ReadAllText(marker) == value;

    private string Lock => Path.Combine(workerFolder, "requirements.lock");

    // what decides whether the models are right: the list of them, not the code that loads them
    private string ModelsMark()
    {
        var text = File.ReadAllText(Path.Combine(workerFolder, "fetch.py")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var at = text.IndexOf("MODELS = (", StringComparison.Ordinal);
        var end = at < 0 ? -1 : text.IndexOf("\n)", at, StringComparison.Ordinal);
        return Sha(System.Text.Encoding.UTF8.GetBytes(end < 0 ? text : text[at..end]));
    }

    public bool PythonDone => Holds(Marker(".python"), sources.Python.Sha256 + sources.Pip.Sha256) && File.Exists(Exe);
    public bool LibrariesDone => PythonDone && Holds(Marker(".libraries"), Fingerprint(Lock));
    public bool ModelsDone
    {
        get
        {
            var marker = Path.Combine(folders.Models, ".fetched");
            var mark = ModelsMark();
            return Holds(marker, mark) || (mark == Dev3Models && Holds(marker, Dev3Fetch));
        }
    }
    public bool Done => LibrariesDone && ModelsDone;

    /// <summary>
    /// The paths of the embeddable Python: it looks nowhere else (no PYTHONPATH, no own folder of a script), so the folder of the worker stands here.
    /// </summary>
    public void WritePaths() => File.WriteAllText(Path.Combine(folders.Python, "python312._pth"), $"python312.zip\n.\nLib\\site-packages\n{workerFolder}\nimport site\n");

    public async Task RunAsync(Action<SetupProgress> progress, CancellationToken ct)
    {
        await CheckAsync(ct);
        var files = LockFile.Parse(File.ReadAllText(Lock));
        var run = new State(this, files, progress);
        try
        {
            using var ticking = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var ticker = run.TickAsync(ticking.Token);
            try
            {
                if (!PythonDone) await PythonAsync(run, ct);
                WritePaths();
                if (!LibrariesDone) await WheelsAsync(run, files, ct);
                List<Func<CancellationToken, Task>> together = [];
                if (!LibrariesDone) together.Add(t => InstallAsync(run, files, t));
                if (!ModelsDone) together.Add(t => ModelsAsync(run, t));
                await TogetherAsync(together, ct);
                run.Finish();
            }
            finally
            {
                await ticking.CancelAsync();
                await ticker;
            }
        }
        catch (IOException e) when (ProblemException.IsDiskFull(e)) { throw new ProblemException(ProblemException.DiskFull); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            log.Write($"setup: {e.GetType().Name}: {e.Message}");
            throw new ProblemException(ProblemException.InstallFailed, e.GetType().Name);
        }
    }

    /// <summary>What is there already, without loading anything: for a setup that is paused.</summary>
    public SetupProgress Snapshot() => new State(this, LockFile.Parse(File.ReadAllText(Lock)), _ => { }).Current();

    // the first failure cancels the others, and is the one that is told
    private static async Task TogetherAsync(IEnumerable<Func<CancellationToken, Task>> work, CancellationToken ct)
    {
        using var all = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var running = work.Select(async one =>
        {
            try { await one(all.Token); }
            catch
            {
                await all.CancelAsync();
                throw;
            }
        }).ToList();
        await Task.WhenAll(running);
    }

    private async Task CheckAsync(CancellationToken ct)
    {
        if (Done) return;
        if (await machine.CardMemoryAsync(ct) < NeededCardMiB) throw new ProblemException(ProblemException.NoCard);
        Directory.CreateDirectory(folders.Large);
        var have = new[] { folders.Python, folders.Models, folders.Cache }.Where(Directory.Exists)
            .Sum(f => new DirectoryInfo(f).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length));
        if (machine.FreeBytes(folders.Large) < NeededBytes - have) throw new ProblemException(ProblemException.DiskFull);
        if (!machine.HasRuntime()) throw new ProblemException(ProblemException.InstallFailed, "Visual C++ runtime is missing");
    }

    private async Task PythonAsync(State run, CancellationToken ct)
    {
        var zip = Path.Combine(folders.Cache, "python.zip");
        var pip = Path.Combine(folders.Cache, "pip.whl");
        run.Step("python", "Python");
        await downloader.GetAsync(sources.Python.Url, zip, sources.Python.Size, sources.Python.Sha256, n => run.Python(0, n), ct);
        await downloader.GetAsync(sources.Pip.Url, pip, sources.Pip.Size, sources.Pip.Sha256, n => run.Python(1, n), ct);
        if (Directory.Exists(folders.Python)) Directory.Delete(folders.Python, true);
        ZipFile.ExtractToDirectory(zip, folders.Python);
        // a wheel is a zip: pip is unpacked where Python looks for it
        ZipFile.ExtractToDirectory(pip, SitePackages, true);
        File.Delete(zip);
        File.Delete(pip);
        WritePaths();
        File.WriteAllText(Marker(".python"), sources.Python.Sha256 + sources.Pip.Sha256);
    }

    // all at once; the downloader lets four requests run, the large files first
    private async Task WheelsAsync(State run, IReadOnlyList<LockedFile> files, CancellationToken ct)
    {
        run.Step("libraries", "");
        await TogetherAsync(files.Select((file, i) => (file, i)).OrderByDescending(x => x.file.Size)
            .Select(x => (Func<CancellationToken, Task>)(t => downloader.GetAsync(x.file.Url, Path.Combine(Wheels, x.file.FileName), x.file.Size, x.file.Sha256, n => run.Wheel(x.i, n), t))), ct);
    }

    private async Task InstallAsync(State run, IReadOnlyList<LockedFile> files, CancellationToken ct)
    {
        run.Installing(true);
        using var counting = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var counter = run.CountAsync(counting.Token);
        try
        {
            // an install that was broken off may have left half a package behind: then everything is put in again
            var installing = Marker(".installing");
            var again = File.Exists(installing);
            File.WriteAllText(installing, "");
            // sox has no wheel; it is built with the setuptools of the lock, which therefore comes first
            var first = Path.Combine(folders.Cache, "first.lock");
            File.WriteAllText(first, string.Join("\n", files.Where(f => f.Name == "setuptools").Select(f => f.Requirement)) + "\n");
            await PipAsync(first, again, ct);
            await PipAsync(Lock, again, ct);
            File.Delete(installing);
            File.WriteAllText(Marker(".libraries"), Fingerprint(Lock));
            Directory.Delete(Wheels, true);
        }
        finally
        {
            await counting.CancelAsync();
            await counter;
        }
        run.Installing(false);
    }

    // --no-compile: Python writes its .pyc files for what it imports, when it does (docs/DECISIONS.md)
    private async Task PipAsync(string requirements, bool again, CancellationToken ct)
    {
        List<string> arguments = ["-m", "pip", "install", "--no-index", "--find-links", Wheels, "--require-hashes", "--no-deps", "--no-build-isolation",
            "--no-compile", "--no-warn-script-location", "--no-cache-dir", "--disable-pip-version-check", "-r", requirements];
        if (again) arguments.Add("--force-reinstall");
        var code = await processes.RunAsync(new Command(Exe, arguments, new Dictionary<string, string> { ["PIP_CONFIG_FILE"] = "NUL", ["PYTHONUTF8"] = "1" }, folders.Large),
            line => log.Write("pip: " + line), ct);
        if (code != 0) throw new ProblemException(machine.FreeBytes(folders.Large) < 500_000_000 ? ProblemException.DiskFull : ProblemException.InstallFailed, "pip ended with " + code);
    }

    private async Task ModelsAsync(State run, CancellationToken ct)
    {
        Directory.CreateDirectory(folders.Models);
        var failure = ProblemException.DownloadFailed;
        run.Step("models", "");
        var code = await processes.RunAsync(new Command(Exe, [Path.Combine(workerFolder, "fetch.py"), "--models", folders.Models], new Dictionary<string, string> { ["PYTHONUTF8"] = "1" }, folders.Large), line =>
        {
            if (Parse(line) is not { } said) log.Write("fetch: " + line);
            else if (said["error"]?.ToString() == ProblemException.DiskFull) failure = ProblemException.DiskFull;
            else if (said["done"] is JsonValue done && said["total"] is JsonValue total)
                run.Models((long)done, (long)total, said["loaded"] is JsonValue loaded ? (long)loaded : 0, said["now"]?.ToString() ?? "");
        }, ct);
        if (code != 0) throw new ProblemException(failure);
        File.WriteAllText(Path.Combine(folders.Models, ".fetched"), ModelsMark());
    }

    // the bytes of the models on disk, whole files and parts (a part in ranges says in its map what it has)
    private long ModelsOnDisk()
    {
        var hub = Path.Combine(folders.Models, "hub");
        if (!Directory.Exists(hub)) return 0;
        long sum = 0;
        foreach (var file in new DirectoryInfo(hub).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            if (file.Name.EndsWith(".map", StringComparison.Ordinal) || file.Name.EndsWith(".new", StringComparison.Ordinal)) continue;
            var map = file.FullName + ".map";
            sum += file.Name.EndsWith(".part", StringComparison.Ordinal) && File.Exists(map) ? MapBytes(map) : file.Length;
        }
        return Math.Min(sum, ModelsBytes);
    }

    private static long MapBytes(string map)
    {
        try { return (JsonNode.Parse(File.ReadAllText(map))?["done"] as JsonArray)?.Sum(n => (long)n!) ?? 0; }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException or FormatException) { return 0; }
    }

    private static string Normal(string name) => System.Text.RegularExpressions.Regex.Replace(name, "[-_.]+", "-").ToLowerInvariant();

    // a library is installed when its .dist-info has a RECORD: pip writes it last
    private IEnumerable<(string Name, DateTime At)> InstalledOnes(HashSet<string> wanted)
    {
        if (!Directory.Exists(SitePackages)) yield break;
        foreach (var folder in Directory.EnumerateDirectories(SitePackages, "*.dist-info"))
        {
            var record = Path.Combine(folder, "RECORD");
            var name = Path.GetFileName(folder)[..^".dist-info".Length];
            var dash = name.IndexOf('-', StringComparison.Ordinal);
            if (dash > 0 && File.Exists(record) && wanted.Contains(Normal(name[..dash]))) yield return (name[..dash], File.GetLastWriteTimeUtc(record));
        }
    }

    private static JsonObject? Parse(string line)
    {
        if (!line.StartsWith('{')) return null;
        try { return JsonNode.Parse(line) as JsonObject; }
        catch (JsonException) { return null; }
    }

    /// <summary>The numbers of one run; every change is told, at most four times a second unless the step changes.</summary>
    private sealed class State
    {
        private readonly Setup _setup;
        private readonly Action<SetupProgress> _told;
        private readonly object _lock = new();
        private readonly IReadOnlyList<LockedFile> _files;
        private readonly HashSet<string> _wanted;
        private readonly long[] _python = new long[2], _wheels;
        private readonly long _pythonBytes, _librariesBytes;
        private long _models, _modelsTotal = ModelsBytes, _fetched, _received0;
        private int _installed;
        private string _step, _now = "", _installNow = "", _modelNow = "", _said = "";
        private bool _installing, _loading;
        private DateTimeOffset _at;

        public State(Setup setup, IReadOnlyList<LockedFile> files, Action<SetupProgress> told)
        {
            (_setup, _files, _told) = (setup, files, told);
            _wanted = files.Select(f => Normal(f.Name)).ToHashSet();
            _pythonBytes = setup.From.Python.Size + setup.From.Pip.Size;
            _librariesBytes = files.Sum(f => f.Size);
            _wheels = new long[files.Count];
            _received0 = setup.Loader.Received;
            var libraries = setup.LibrariesDone;
            if (setup.PythonDone) (_python[0], _python[1]) = (setup.From.Python.Size, setup.From.Pip.Size);
            else
            {
                _python[0] = Downloader.OnDisk(Path.Combine(setup.Where.Cache, "python.zip"), setup.From.Python.Size);
                _python[1] = Downloader.OnDisk(Path.Combine(setup.Where.Cache, "pip.whl"), setup.From.Pip.Size);
            }
            for (var i = 0; i < files.Count; i++)
                _wheels[i] = libraries ? files[i].Size : Downloader.OnDisk(Path.Combine(setup.Wheels, files[i].FileName), files[i].Size);
            _installed = libraries ? files.Count : setup.InstalledOnes(_wanted).Count();
            _models = setup.ModelsDone ? ModelsBytes : setup.ModelsOnDisk();
            _step = !setup.PythonDone ? "python" : libraries ? "models" : "libraries";
        }

        public void Step(string step, string now)
        {
            lock (_lock)
            {
                // while the libraries are installed the models are the step an older app shows: it has bytes
                _step = step;
                _now = now;
                _loading = true;
                Tell(true);
            }
        }

        public void Python(int which, long bytes)
        {
            lock (_lock)
            {
                _python[which] = bytes;
                Tell(false);
            }
        }

        public void Wheel(int i, long bytes)
        {
            lock (_lock)
            {
                _wheels[i] = bytes;
                Tell(false);
            }
        }

        public void Installing(bool on)
        {
            lock (_lock)
            {
                _installing = on;
                if (!on) _installed = _files.Count;
                Tell(true);
            }
        }

        public void Models(long done, long total, long loaded, string now)
        {
            lock (_lock)
            {
                (_models, _modelsTotal, _fetched, _modelNow) = (done, total, loaded, now);
                Tell(false);
            }
        }

        public void Finish()
        {
            lock (_lock)
            {
                _models = _modelsTotal;
                _installed = _files.Count;
                Tell(true);
            }
        }

        public async Task CountAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                var there = _setup.InstalledOnes(_wanted).ToList();
                lock (_lock)
                {
                    _installed = Math.Max(_installed, there.Count);
                    if (there.Count > 0) _installNow = there.MaxBy(x => x.At).Name;
                    Tell(false);
                }
                try { await Task.Delay(1000, ct); }
                catch (OperationCanceledException) { }
            }
        }

        // the speed and the time left move even when nothing else does
        public async Task TickAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try { await Task.Delay(1000, ct); }
                catch (OperationCanceledException) { break; }
                lock (_lock) Tell(true);
            }
        }

        public SetupProgress Current()
        {
            lock (_lock) return Make(speed: null);
        }

        private void Tell(bool force)
        {
            var now = _setup._clock.GetUtcNow();
            if (!force && _said == _step && now - _at < TimeSpan.FromMilliseconds(250)) return;
            (_said, _at) = (_step, now);
            var received = _setup.Loader.Received - _received0 + _fetched;
            _told(Make(_loading ? _setup._meter.Speed(received) : null));
        }

        private SetupProgress Make(long? speed)
        {
            var libraries = new Amount(_python[0] + _python[1] + _wheels.Sum(), _pythonBytes + _librariesBytes);
            var parts = new Parts(libraries, new Amount(_installed, _files.Count), new Amount(_models, _modelsTotal));
            var step = _step == "models" && _installing && _models >= _modelsTotal ? "libraries" : _step;
            var (done, total) = step switch
            {
                "python" => (_python[0] + _python[1], _pythonBytes),
                "libraries" => (_wheels.Sum(), _librariesBytes),
                _ => (_models, _modelsTotal),
            };
            return new(step, done, total, parts, _setup._meter.Percent(parts), speed, SetupMeter.Left(parts, speed), NowText(), _installing);
        }

        // what happens now, for "Details": the install, else the largest file in hand
        private string NowText()
        {
            if (_installing) return _installNow;
            if (_step == "models") return _modelNow;
            if (_step != "libraries") return _now;
            var busy = _files.Select((f, i) => (f, i)).Where(x => _wheels[x.i] > 0 && _wheels[x.i] < x.f.Size).Select(x => x.f).MaxBy(f => f.Size);
            return busy is null ? "" : busy.Name;
        }
    }
}
