using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace NovelStudio.Speaker;

/// <summary>Something went wrong that the person is told as a problem (the codes of the contract).</summary>
public sealed class ProblemException(string code, string detail = "") : Exception($"{code} {detail}")
{
    public const string NoCard = "no_card", DiskFull = "disk_full", DownloadFailed = "download_failed", InstallFailed = "install_failed", WorkerStopped = "worker_stopped";

    public string Code { get; } = code;

    public static bool IsDiskFull(Exception e) => e is IOException && (e.HResult & 0xFFFF) is 112 or 39 or 28;
}

/// <summary>
/// A file fetched into <c>.part</c>, checked by SHA-256 before it gets its name. At most <see cref="Connections"/> requests run at once
/// for all files together: a large file in ranges, small ones side by side. A range goes on where it was after a break; which bytes of a
/// large file are there stands in <c>.part.map</c>, a <c>.part</c> without one is one contiguous beginning.
/// </summary>
public sealed class Downloader(HttpClient http, Func<TimeSpan, CancellationToken, Task>? wait = null)
{
    public const int Connections = 4;
    private readonly Func<TimeSpan, CancellationToken, Task> _wait = wait ?? Task.Delay;
    private readonly SemaphoreSlim _slots = new(Connections, Connections);
    private long _received;

    /// <summary>A file larger than this is loaded in ranges of <see cref="RangeSize"/>.</summary>
    public long SplitOver { get; init; } = 64 << 20;
    public long RangeSize { get; init; } = 32 << 20;

    /// <summary>The bytes that came from the network, of all files: the speed comes from it.</summary>
    public long Received => Interlocked.Read(ref _received);

    public static HttpClient Client() => new(new SocketsHttpHandler { UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>The bytes of a file that are on disk already, finished or not.</summary>
    public static long OnDisk(string target, long size)
    {
        if (File.Exists(target) && new FileInfo(target).Length == size) return size;
        var part = new FileInfo(target + ".part");
        if (!part.Exists || part.Length > size) return 0;
        var map = target + ".part.map";
        if (!File.Exists(map)) return part.Length;
        return ReadMap(map, size) is { } saved ? saved.Done.Sum() : 0;
    }

    /// <summary><paramref name="got"/> is told the bytes of this file that are on disk now; one call at a time.</summary>
    public async Task GetAsync(string url, string target, long size, string sha256, Action<long> got, CancellationToken ct)
    {
        if (File.Exists(target) && new FileInfo(target).Length == size)
        {
            got(size);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var file = new Part(url, target, size, size > SplitOver ? RangeSize : Math.Max(size, 1), got);
        try
        {
            await FetchAsync(file, ct);
        }
        catch (IOException e) when (ProblemException.IsDiskFull(e)) { throw new ProblemException(ProblemException.DiskFull); }
        if (new FileInfo(file.Path).Length != size || !string.Equals(await HashAsync(file.Path, ct), sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(file.Path);
            File.Delete(file.Map);
            throw new ProblemException(ProblemException.DownloadFailed, System.IO.Path.GetFileName(target) + " does not match its hash");
        }
        File.Move(file.Path, target, true);
        File.Delete(file.Map);
    }

    public static async Task<string> HashAsync(string file, CancellationToken ct)
    {
        await using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
    }

    private sealed record Saved(long RangeSize, long[] Done);

    private static Saved? ReadMap(string map, long size)
    {
        try
        {
            var numbers = File.ReadAllText(map).Split(' ').Select(n => long.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            // size, range, then the bytes of each range
            if (numbers.Length < 3 || numbers[0] != size || numbers[1] <= 0 || numbers.Length - 2 != (size + numbers[1] - 1) / numbers[1]) return null;
            var done = numbers[2..];
            return done.Select((d, i) => d >= 0 && d <= Math.Min(numbers[1], size - i * numbers[1])).All(ok => ok) ? new Saved(numbers[1], done) : null;
        }
        catch (Exception e) when (e is IOException or FormatException or OverflowException) { return null; }
    }

    private sealed class Part(string url, string target, long size, long rangeSize, Action<long> got)
    {
        public readonly string Url = url, Path = target + ".part", Map = target + ".part.map";
        public readonly long Size = size;
        public readonly object Lock = new();
        public long RangeSize = rangeSize;
        public long[] Done = [];
        public object? Owner;       // the server ignores Range: this one request loads the whole file
        private long _saved;

        public long Length(int i) => Math.Min(RangeSize, Size - i * RangeSize);

        public void Tell() => got(Done.Sum());

        /// <summary>What an earlier run left; the map is written before anything is written out of order.</summary>
        public void Open()
        {
            var have = File.Exists(Path) ? new FileInfo(Path).Length : 0;
            var saved = File.Exists(Map) ? ReadMap(Map, Size) : null;
            if (have > Size || (File.Exists(Map) && saved is null))
            {
                File.Delete(Path);       // what is where in the file is not known
                File.Delete(Map);
                (have, saved) = (0, null);
            }
            if (saved is not null) RangeSize = saved.RangeSize;
            Done = new long[Math.Max(1, (Size + RangeSize - 1) / RangeSize)];
            for (var i = 0; i < Done.Length; i++)
            {
                var there = Math.Clamp(have - i * RangeSize, 0, Length(i));
                Done[i] = saved is null ? there : Math.Min(saved.Done[i], there);
            }
            using (new FileStream(Path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite)) { }
            Save(true);
        }

        public void Save(bool force = false)
        {
            lock (Lock)
            {
                if (Done.Length < 2 || (!force && Environment.TickCount64 - _saved < 1000)) return;
                _saved = Environment.TickCount64;
                File.WriteAllText(Map + ".new", string.Join(' ', new[] { Size, RangeSize }.Concat(Done)));
                File.Move(Map + ".new", Map, true);
            }
        }
    }

    // the ranges are started in their order, so the writes stay near the end of what is there
    private async Task FetchAsync(Part file, CancellationToken ct)
    {
        file.Open();
        file.Tell();
        using var others = CancellationTokenSource.CreateLinkedTokenSource(ct);
        List<Task> ranges = [];
        try
        {
            for (var i = 0; i < file.Done.Length && !others.IsCancellationRequested && file.Owner is null; i++)
            {
                if (file.Done[i] >= file.Length(i)) continue;
                await _slots.WaitAsync(others.Token);
                if (file.Owner is not null)
                {
                    _slots.Release();
                    break;
                }
                ranges.Add(RangeAsync(file, i, others));
            }
        }
        catch (OperationCanceledException) when (others.IsCancellationRequested) { /* a range failed, or the caller ends it */ }
        finally
        {
            try { await Task.WhenAll(ranges); }
            catch (Exception) { /* the first failure is taken below */ }
            if (File.Exists(file.Path)) file.Save(true);
        }
        ct.ThrowIfCancellationRequested();
        if (ranges.FirstOrDefault(t => t.IsFaulted)?.Exception?.InnerException is { } failed)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failed);
    }

    // holds one of the slots until the range is there
    private async Task RangeAsync(Part file, int i, CancellationTokenSource others)
    {
        var me = new object();
        var ct = others.Token;
        try
        {
            for (var tries = 1; ; tries++)
            {
                try
                {
                    await RequestAsync(file, i, me, ct);
                    return;
                }
                catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or IOException or OperationCanceledException)
                {
                    if (ProblemException.IsDiskFull(e)) throw;
                    if (tries >= 5) throw new ProblemException(ProblemException.DownloadFailed, System.IO.Path.GetFileName(file.Path) + " " + e.GetType().Name);
                    await _wait(TimeSpan.FromSeconds(2 * tries), ct);
                }
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // a connection that is torn down by the cancel is no failure of its own
            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            await others.CancelAsync();
            throw;
        }
        finally { _slots.Release(); }
    }

    private async Task RequestAsync(Part file, int i, object me, CancellationToken ct)
    {
        long at, end;
        lock (file.Lock)
        {
            if (file.Owner is not null)
            {
                if (file.Owner != me) return;
                file.Done[0] = 0;       // without Range there is no going on: the whole file from the start
                i = 0;
            }
            at = i * file.RangeSize + file.Done[i];
            end = i * file.RangeSize + file.Length(i);
        }
        if (at >= end) return;
        using var request = new HttpRequestMessage(HttpMethod.Get, file.Url);
        var ranged = file.Owner is null && (at > 0 || end < file.Size);
        if (ranged) request.Headers.Range = new RangeHeaderValue(at, end < file.Size ? end - 1 : null);
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        idle.CancelAfter(TimeSpan.FromSeconds(60));
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token);
        response.EnsureSuccessStatusCode();
        var whole = ranged && response.StatusCode != HttpStatusCode.PartialContent;       // the server sends it all
        if (whole)
        {
            lock (file.Lock)
            {
                if (file.Owner is not null) return;
                file.Owner = me;
                file.RangeSize = Math.Max(file.Size, 1);
                file.Done = [0];
                File.Delete(file.Map);
                file.Tell();
            }
            (i, at, end) = (0, 0, file.Size);
        }
        await using var source = await response.Content.ReadAsStreamAsync(idle.Token);
        await using var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 1);
        stream.Position = at;
        var buffer = new byte[1 << 17];
        while (at < end)
        {
            var n = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, end - at)), idle.Token);
            if (n == 0) throw new IOException("the connection ended early");
            idle.CancelAfter(TimeSpan.FromSeconds(60));
            await stream.WriteAsync(buffer.AsMemory(0, n), ct);
            await stream.FlushAsync(ct);
            at += n;
            Interlocked.Add(ref _received, n);
            lock (file.Lock)
            {
                if (file.Owner is not null && file.Owner != me) return;
                file.Done[i] += n;
                file.Tell();
            }
            file.Save();
        }
    }
}
