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

/// <summary>Where the setup is: the step of the contract (python, libraries, models), its bytes, and the bytes of the whole setup.</summary>
public sealed record SetupProgress(string Step, long Done, long Total, long AllDone, long AllTotal, bool Installing = false);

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

/// <summary>Check, Python, libraries, models: each step knows whether it is done and goes on where it was.</summary>
public sealed class Setup(Folders folders, string workerFolder, IMachine machine, IProcesses processes, Downloader downloader, Sources sources, Log log)
{
    public const long ModelsBytes = 10_690_000_000, NeededBytes = 25_000_000_000, NeededCardMiB = 7600;

    private string Exe => Path.Combine(folders.Python, "python.exe");
    private string Wheels => Path.Combine(folders.Cache, "wheels");
    private string Marker(string name) => Path.Combine(folders.Python, name);

    private static string Fingerprint(string file) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));

    private static bool Holds(string marker, string value) => File.Exists(marker) && File.ReadAllText(marker) == value;

    private string Lock => Path.Combine(workerFolder, "requirements.lock");

    public bool PythonDone => Holds(Marker(".python"), sources.Python.Sha256 + sources.Pip.Sha256) && File.Exists(Exe);
    public bool LibrariesDone => PythonDone && Holds(Marker(".libraries"), Fingerprint(Lock));
    public bool ModelsDone => Holds(Path.Combine(folders.Models, ".fetched"), Fingerprint(Path.Combine(workerFolder, "fetch.py")));
    public bool Done => LibrariesDone && ModelsDone;

    /// <summary>
    /// The paths of the embeddable Python: it looks nowhere else (no PYTHONPATH, no own folder of a script), so the folder of the worker stands here.
    /// </summary>
    public void WritePaths() => File.WriteAllText(Path.Combine(folders.Python, "python312._pth"), $"python312.zip\n.\nLib\\site-packages\n{workerFolder}\nimport site\n");

    public async Task RunAsync(Action<SetupProgress> progress, CancellationToken ct)
    {
        await CheckAsync(ct);
        var files = LockFile.Parse(File.ReadAllText(Lock));
        var pythonBytes = sources.Python.Size + sources.Pip.Size;
        var libraryBytes = files.Sum(f => f.Size);
        var all = pythonBytes + libraryBytes + ModelsBytes;
        try
        {
            if (!PythonDone) await PythonAsync((done, installing) => progress(new("python", done, pythonBytes, done, all, installing)), ct);
            WritePaths();
            if (!LibrariesDone) await LibrariesAsync(files, (done, installing) => progress(new("libraries", done, libraryBytes, pythonBytes + done, all, installing)), ct);
            if (!ModelsDone) await ModelsAsync((done, total) => progress(new("models", done, total, pythonBytes + libraryBytes + done, pythonBytes + libraryBytes + total)), ct);
        }
        catch (IOException e) when (ProblemException.IsDiskFull(e)) { throw new ProblemException(ProblemException.DiskFull); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            log.Write($"setup: {e.GetType().Name}: {e.Message}");
            throw new ProblemException(ProblemException.InstallFailed, e.GetType().Name);
        }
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

    private async Task PythonAsync(Action<long, bool> progress, CancellationToken ct)
    {
        var zip = Path.Combine(folders.Cache, "python.zip");
        var pip = Path.Combine(folders.Cache, "pip.whl");
        await downloader.GetAsync(sources.Python.Url, zip, sources.Python.Size, sources.Python.Sha256, n => progress(n, false), ct);
        await downloader.GetAsync(sources.Pip.Url, pip, sources.Pip.Size, sources.Pip.Sha256, n => progress(sources.Python.Size + n, false), ct);
        progress(sources.Python.Size + sources.Pip.Size, true);
        if (Directory.Exists(folders.Python)) Directory.Delete(folders.Python, true);
        ZipFile.ExtractToDirectory(zip, folders.Python);
        // a wheel is a zip: pip is unpacked where Python looks for it
        ZipFile.ExtractToDirectory(pip, Path.Combine(folders.Python, "Lib", "site-packages"), true);
        File.Delete(zip);
        File.Delete(pip);
        WritePaths();
        File.WriteAllText(Marker(".python"), sources.Python.Sha256 + sources.Pip.Sha256);
    }

    private async Task LibrariesAsync(IReadOnlyList<LockedFile> files, Action<long, bool> progress, CancellationToken ct)
    {
        long before = 0;
        foreach (var file in files)
        {
            await downloader.GetAsync(file.Url, Path.Combine(Wheels, file.FileName), file.Size, file.Sha256, n => progress(before + n, false), ct);
            before += file.Size;
        }
        progress(before, true);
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

    private async Task PipAsync(string requirements, bool again, CancellationToken ct)
    {
        List<string> arguments = ["-m", "pip", "install", "--no-index", "--find-links", Wheels, "--require-hashes", "--no-deps", "--no-build-isolation",
            "--no-warn-script-location", "--no-cache-dir", "--disable-pip-version-check", "-r", requirements];
        if (again) arguments.Add("--force-reinstall");
        var code = await processes.RunAsync(new Command(Exe, arguments, new Dictionary<string, string> { ["PIP_CONFIG_FILE"] = "NUL", ["PYTHONUTF8"] = "1" }, folders.Large),
            line => log.Write("pip: " + line), ct);
        if (code != 0) throw new ProblemException(ProblemException.InstallFailed, "pip ended with " + code);
    }

    private async Task ModelsAsync(Action<long, long> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(folders.Models);
        var failure = ProblemException.DownloadFailed;
        var code = await processes.RunAsync(new Command(Exe, [Path.Combine(workerFolder, "fetch.py"), "--models", folders.Models], new Dictionary<string, string> { ["PYTHONUTF8"] = "1" }, folders.Large), line =>
        {
            if (Parse(line) is not { } said) log.Write("fetch: " + line);
            else if (said["error"]?.ToString() == ProblemException.DiskFull) failure = ProblemException.DiskFull;
            else if (said["done"] is JsonValue done && said["total"] is JsonValue total) progress((long)done, (long)total);
        }, ct);
        if (code != 0) throw new ProblemException(failure);
        File.WriteAllText(Path.Combine(folders.Models, ".fetched"), Fingerprint(Path.Combine(workerFolder, "fetch.py")));
    }

    private static JsonObject? Parse(string line)
    {
        if (!line.StartsWith('{')) return null;
        try { return JsonNode.Parse(line) as JsonObject; }
        catch (JsonException) { return null; }
    }
}
