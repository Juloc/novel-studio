using System.IO.Compression;
using System.Security.Cryptography;

namespace NovelStudio.Speaker.Tests;

public class SetupTests : IDisposable
{
    private readonly Temp _temp = new();
    private readonly Dictionary<string, byte[]> _files = [];
    private readonly FakeServer _server;
    private readonly FakeMachine _machine = new();
    private readonly HttpClient _http = Downloader.Client();
    private int _cut = -1;
    private int _pip, _fetch;

    public SetupTests()
    {
        _files["/python.zip"] = Zip(("python.exe", "py"), ("python312._pth", "x"));
        _files["/pip.whl"] = Zip(("pip/__init__.py", ""));
        _files["/setuptools.whl"] = "setuptools"u8.ToArray();
        _files["/big.whl"] = RandomNumberGenerator.GetBytes(500_000);
        _server = new FakeServer(a => _files.TryGetValue(a.Path, out var body) ? new Answer(200, body, Cut: a.Path == "/big.whl" && _cut >= 0 ? Interlocked.Exchange(ref _cut, -1) : -1) : new Answer(404));
    }

    public void Dispose()
    {
        _server.Dispose();
        _http.Dispose();
        _temp.Dispose();
    }

    private static byte[] Zip(params (string Name, string Text)[] entries)
    {
        using var into = new MemoryStream();
        using (var zip = new ZipArchive(into, ZipArchiveMode.Create, true))
            foreach (var (name, text) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        return into.ToArray();
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private Downloadable At(string path, string? sha = null) => new(_server.Url + path, _files[path].Length, sha ?? Sha(_files[path]));

    private string Workers(string? bigHash = null)
    {
        var folder = Path.Combine(_temp.Path, "worker");
        Directory.CreateDirectory(folder);
        var lines = string.Concat(new[] { ("setuptools", "/setuptools.whl"), ("big", "/big.whl") }.Select(p =>
            $"# file: {_files[p.Item2].Length} {_server.Url}{p.Item2}\n{p.Item1}==1.0 \\\n    --hash=sha256:{(p.Item1 == "big" && bigHash is not null ? bigHash : Sha(_files[p.Item2]))}\n"));
        File.WriteAllText(Path.Combine(folder, "requirements.lock"), "# c\n--extra-index-url https://download.pytorch.org/whl/cu128\n" + lines);
        File.WriteAllText(Path.Combine(folder, "fetch.py"), "v1");
        return folder;
    }

    private Setup Make(string workers, string? pythonHash = null)
    {
        var processes = new FakeProcesses((command, line, _) =>
        {
            if (command.Arguments.Contains("pip")) { _pip++; return Task.FromResult(0); }
            _fetch++;
            line("{\"done\": 5, \"total\": 10}");
            line("{\"done\": 10, \"total\": 10}");
            return Task.FromResult(0);
        });
        return new Setup(_temp.Folders, workers, _machine, processes, new Downloader(_http, (_, _) => Task.CompletedTask), new Sources(At("/python.zip", pythonHash), At("/pip.whl")), new Log(_temp.Path));
    }

    [Fact]
    public async Task Every_step_once_with_progress()
    {
        var workers = Workers();
        var seen = new List<SetupProgress>();
        var setup = Make(workers);
        Assert.False(setup.Done);
        await setup.RunAsync(seen.Add, CancellationToken.None);
        Assert.True(setup.Done);
        Assert.Equal(["python", "libraries", "models"], seen.Select(p => p.Step).Distinct());
        Assert.Equal(2, _pip);                                   // setuptools first, then everything
        Assert.Contains(workers, File.ReadAllText(Path.Combine(_temp.Folders.Python, "python312._pth")));
        Assert.True(File.Exists(Path.Combine(_temp.Folders.Python, "Lib", "site-packages", "pip", "__init__.py")));
        var asked = _server.Asked.Count;
        await Make(workers).RunAsync(_ => { }, CancellationToken.None);
        Assert.Equal((asked, 2, 1), (_server.Asked.Count, _pip, _fetch));
    }

    [Fact]
    public async Task It_goes_on_after_a_break()
    {
        _cut = 1000;
        await Make(Workers()).RunAsync(_ => { }, CancellationToken.None);
        var ranges = _server.Asked.Where(a => a.Path == "/big.whl").Select(a => a.Range).ToList();
        Assert.Equal(2, ranges.Count);
        Assert.StartsWith("bytes=", ranges[1]!);
    }

    [Fact]
    public async Task It_goes_on_from_the_part_of_an_earlier_run()
    {
        var workers = Workers();
        var wheels = Path.Combine(_temp.Folders.Cache, "wheels");
        Directory.CreateDirectory(wheels);
        File.WriteAllBytes(Path.Combine(wheels, "big.whl.part"), _files["/big.whl"][..1234]);
        await Make(workers).RunAsync(_ => { }, CancellationToken.None);
        Assert.Equal("bytes=1234-", _server.Asked.Single(a => a.Path == "/big.whl").Range);
    }

    [Fact]
    public async Task A_wrong_hash_of_python_is_refused()
    {
        var e = await Assert.ThrowsAsync<ProblemException>(() => Make(Workers(), pythonHash: new string('0', 64)).RunAsync(_ => { }, CancellationToken.None));
        Assert.Equal(ProblemException.DownloadFailed, e.Code);
        Assert.False(File.Exists(Path.Combine(_temp.Folders.Python, "python.exe")));
        Assert.False(File.Exists(Path.Combine(_temp.Folders.Cache, "python.zip")));
    }

    [Fact]
    public async Task A_wrong_hash_of_a_library_is_refused()
    {
        var e = await Assert.ThrowsAsync<ProblemException>(() => Make(Workers(bigHash: new string('1', 64))).RunAsync(_ => { }, CancellationToken.None));
        Assert.Equal(ProblemException.DownloadFailed, e.Code);
        Assert.Equal(0, _pip);
    }

    [Theory]
    [InlineData(0, 100_000_000_000, true, "no_card")]
    [InlineData(6144, 100_000_000_000, true, "no_card")]
    [InlineData(8188, 1_000_000_000, true, "disk_full")]
    [InlineData(8188, 100_000_000_000, false, "install_failed")]
    public async Task The_check_comes_before_any_download(long card, long free, bool runtime, string code)
    {
        (_machine.Card, _machine.Free, _machine.Runtime) = (card, free, runtime);
        var e = await Assert.ThrowsAsync<ProblemException>(() => Make(Workers()).RunAsync(_ => { }, CancellationToken.None));
        Assert.Equal(code, e.Code);
        Assert.Empty(_server.Asked);
    }

    [Fact]
    public void The_lock_of_the_worker_is_whole()
    {
        var folders = _temp.Folders;
        var written = WorkerFiles.Write(folders, "1.0");
        var files = LockFile.Parse(File.ReadAllText(Path.Combine(written, "requirements.lock")));
        Assert.Contains(files, f => f.Name == "torch" && f.FileName == "torch-2.9.1+cu128-cp312-cp312-win_amd64.whl");
        Assert.Contains(files, f => f.Name == "setuptools");
        Assert.All(files, f => Assert.Contains(new Uri(f.Url).Host, new[] { "files.pythonhosted.org", "download.pytorch.org" }));
        Assert.True(File.Exists(Path.Combine(written, "main.py")) && File.Exists(Path.Combine(written, "fetch.py")));
        Assert.Throws<InvalidDataException>(() => LockFile.Parse("unlisted==1.0\n"));
        WorkerFiles.Write(folders, "1.1");
        Assert.False(Directory.Exists(written));
    }
}
