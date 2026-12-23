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

/// <summary>A file fetched into <c>.part</c>, continued with a Range request after a break, checked by SHA-256 before it gets its name.</summary>
public sealed class Downloader(HttpClient http, Func<TimeSpan, CancellationToken, Task>? wait = null)
{
    private readonly Func<TimeSpan, CancellationToken, Task> _wait = wait ?? Task.Delay;

    public static HttpClient Client() => new(new SocketsHttpHandler { UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary><paramref name="got"/> is told the bytes of this file that are on disk now.</summary>
    public async Task GetAsync(string url, string target, long size, string sha256, Action<long> got, CancellationToken ct)
    {
        if (File.Exists(target) && new FileInfo(target).Length == size)
        {
            got(size);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var part = target + ".part";
        for (var tries = 1; ; tries++)
        {
            try
            {
                await FetchAsync(url, part, size, got, ct);
                break;
            }
            catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or IOException or OperationCanceledException)
            {
                if (ProblemException.IsDiskFull(e)) throw new ProblemException(ProblemException.DiskFull);
                if (tries >= 5) throw new ProblemException(ProblemException.DownloadFailed, Path.GetFileName(target) + " " + e.GetType().Name);
                await _wait(TimeSpan.FromSeconds(2 * tries), ct);
            }
        }
        if (new FileInfo(part).Length != size || !string.Equals(await HashAsync(part, ct), sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(part);
            throw new ProblemException(ProblemException.DownloadFailed, Path.GetFileName(target) + " does not match its hash");
        }
        File.Move(part, target, true);
    }

    public static async Task<string> HashAsync(string file, CancellationToken ct)
    {
        await using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
    }

    private async Task FetchAsync(string url, string part, long size, Action<long> got, CancellationToken ct)
    {
        var have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > size) { File.Delete(part); have = 0; }
        got(have);
        if (have == size) return;
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (have > 0) request.Headers.Range = new RangeHeaderValue(have, null);
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        idle.CancelAfter(TimeSpan.FromSeconds(60));
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token);
        response.EnsureSuccessStatusCode();
        if (have > 0 && response.StatusCode != HttpStatusCode.PartialContent) have = 0;       // the server sends it all again
        await using var source = await response.Content.ReadAsStreamAsync(idle.Token);
        await using var file = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write);
        var buffer = new byte[1 << 17];
        for (int n; (n = await source.ReadAsync(buffer, idle.Token)) > 0;)
        {
            idle.CancelAfter(TimeSpan.FromSeconds(60));
            if ((have += n) > size) throw new IOException("the file is longer than it should be");
            await file.WriteAsync(buffer.AsMemory(0, n), ct);
            got(have);
        }
        if (have < size) throw new IOException("the connection ended early");
    }
}
