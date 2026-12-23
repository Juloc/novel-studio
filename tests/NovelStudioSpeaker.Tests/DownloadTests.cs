using System.Security.Cryptography;

namespace NovelStudio.Speaker.Tests;

/// <summary>The downloader: ranges over at most four connections, breaks, parts of earlier runs, servers without Range, wrong hashes, a full disk.</summary>
public class DownloadTests : IDisposable
{
    private readonly Temp _temp = new();
    private readonly HttpClient _http = Downloader.Client();
    private readonly byte[] _data = RandomNumberGenerator.GetBytes(300_000);       // 8 ranges of 40 000
    private Func<Asked, Answer>? _answer;
    private readonly FakeServer _server;
    private readonly List<long> _got = [];

    public DownloadTests() => _server = new FakeServer(a => _answer?.Invoke(a) ?? new Answer(200, _data));

    public void Dispose()
    {
        _server.Dispose();
        _http.Dispose();
        _temp.Dispose();
    }

    private string Target => Path.Combine(_temp.Path, "file.bin");

    private string Sha => Convert.ToHexStringLower(SHA256.HashData(_data));

    private Downloader Make() => new(_http, (_, _) => Task.CompletedTask) { SplitOver = 50_000, RangeSize = 40_000 };

    private Task GetAsync(Downloader downloader, string? sha = null, CancellationToken ct = default) =>
        downloader.GetAsync(_server.Url + "/file", Target, _data.Length, sha ?? Sha, n => { lock (_got) _got.Add(n); }, ct);

    private void Whole()
    {
        Assert.Equal(_data, File.ReadAllBytes(Target));
        Assert.False(File.Exists(Target + ".part"));
        Assert.False(File.Exists(Target + ".part.map"));
    }

    [Fact]
    public async Task A_large_file_comes_in_ranges_over_at_most_four_connections()
    {
        _answer = _ => new Answer(200, _data, Delay: 50);
        var downloader = Make();
        await GetAsync(downloader);
        Whole();
        Assert.Equal(8, _server.Asked.Count);
        Assert.InRange(_server.Most, 2, Downloader.Connections);
        Assert.Equal(_data.Length, downloader.Received);
        Assert.Equal(_data.Length, _got[^1]);
        Assert.Equal(_got.Order(), _got);
    }

    [Fact]
    public async Task Small_files_come_side_by_side()
    {
        _answer = _ => new Answer(200, _data, Delay: 50);
        var downloader = new Downloader(_http);
        await Task.WhenAll(Enumerable.Range(0, 12).Select(i => downloader.GetAsync(_server.Url + "/f", Path.Combine(_temp.Path, $"{i}"), _data.Length, Sha, _ => { }, CancellationToken.None)));
        Assert.InRange(_server.Most, 2, Downloader.Connections);
    }

    [Fact]
    public async Task Every_range_survives_a_break()
    {
        var cut = 3;
        _answer = _ => new Answer(200, _data, Cut: Interlocked.Decrement(ref cut) >= 0 ? 1000 : -1);
        await GetAsync(Make());
        Whole();
        Assert.Equal(11, _server.Asked.Count);
    }

    [Fact]
    public async Task A_run_that_gives_up_is_continued_by_the_next()
    {
        _answer = _ => new Answer(200, _data, Cut: 500);
        var e = await Assert.ThrowsAsync<ProblemException>(() => GetAsync(Make()));
        Assert.Equal(ProblemException.DownloadFailed, e.Code);
        var there = Downloader.OnDisk(Target, _data.Length);
        Assert.InRange(there, 1, _data.Length - 1);
        _answer = null;
        var downloader = Make();
        await GetAsync(downloader);
        Whole();
        Assert.Equal(_data.Length - there, downloader.Received);
    }

    [Fact]
    public async Task A_pause_keeps_what_is_there()
    {
        using var pause = new CancellationTokenSource();
        var asked = 0;
        _answer = _ => new Answer(200, _data, Delay: Interlocked.Increment(ref asked) > 4 ? 2000 : 0);
        var running = GetAsync(Make(), ct: pause.Token);
        await Wait.For(() => { lock (_got) return _got.Count > 0 && _got[^1] >= 40_000; });
        await pause.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        var there = Downloader.OnDisk(Target, _data.Length);
        Assert.InRange(there, 40_000, _data.Length - 1);
        _answer = null;
        var downloader = Make();
        await GetAsync(downloader);
        Whole();
        Assert.Equal(_data.Length - there, downloader.Received);
    }

    [Fact]
    public async Task A_part_of_the_present_version_is_continued()
    {
        File.WriteAllBytes(Target + ".part", _data[..90_000]);
        var downloader = Make();
        await GetAsync(downloader);
        Whole();
        Assert.Equal(_data.Length - 90_000, downloader.Received);
        Assert.Contains(_server.Asked, a => a.Range == "bytes=90000-119999");
        Assert.DoesNotContain(_server.Asked, a => a.Range?.StartsWith("bytes=0-", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task A_map_that_cannot_be_read_starts_the_file_again()
    {
        File.WriteAllBytes(Target + ".part", new byte[_data.Length]);
        File.WriteAllText(Target + ".part.map", "300000 40000 x");
        await GetAsync(Make());
        Whole();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task A_server_that_ignores_Range_still_works(int breaks)
    {
        var cut = breaks;
        _answer = _ => new Answer(200, _data, NoRanges: true, Cut: Interlocked.Decrement(ref cut) >= 0 ? 1000 : -1);
        File.WriteAllBytes(Target + ".part", _data[..1000]);
        await GetAsync(Make());
        Whole();
        Assert.Equal(_data.Length, _got[^1]);
    }

    [Fact]
    public async Task A_wrong_hash_is_refused_and_nothing_stays()
    {
        var e = await Assert.ThrowsAsync<ProblemException>(() => GetAsync(Make(), sha: new string('0', 64)));
        Assert.Equal(ProblemException.DownloadFailed, e.Code);
        Assert.False(File.Exists(Target) || File.Exists(Target + ".part") || File.Exists(Target + ".part.map"));
    }

    [Fact]
    public async Task A_full_disk_is_said_as_such()
    {
        var full = new IOException("full", unchecked((int)0x80070070));
        var downloader = Make();
        var e = await Assert.ThrowsAsync<ProblemException>(() => downloader.GetAsync(_server.Url + "/file", Target, _data.Length, Sha, n => { if (n > 0) throw full; }, CancellationToken.None));
        Assert.Equal(ProblemException.DiskFull, e.Code);
    }
}
