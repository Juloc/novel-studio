using System.Net;
using System.Text;

namespace NovelStudio.Speaker.Tests;

/// <summary>A folder of its own for a test, gone afterwards.</summary>
public sealed class Temp : IDisposable
{
    public string Path { get; } = System.IO.Directory.CreateTempSubdirectory("speaker-test-").FullName;

    public Folders Folders => new(System.IO.Path.Combine(Path, "data"), System.IO.Path.Combine(Path, "install"));

    public void Dispose()
    {
        try { System.IO.Directory.Delete(Path, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

public sealed record Asked(string Method, string Path, string? Authorization, string Body, string? Range);

public sealed record Answer(int Status, byte[]? Body = null, string? Location = null, int Cut = -1, bool NoRanges = false, int Delay = 0)
{
    public static Answer Json(string json, int status = 200) => new(status, Encoding.UTF8.GetBytes(json));
}

/// <summary>A stand-in server on localhost: the app, or a place files are downloaded from.</summary>
public sealed class FakeServer : IDisposable
{
    private readonly HttpListener _listener;
    private readonly List<Asked> _asked = [];

    public FakeServer(Func<Asked, Answer> answer)
    {
        for (var tries = 0; ; tries++)
        {
            Url = $"http://127.0.0.1:{Random.Shared.Next(20000, 40000)}";
            _listener = new HttpListener();
            _listener.Prefixes.Add(Url + "/");
            try
            {
                _listener.Start();
                break;
            }
            catch (HttpListenerException) when (tries < 30) { }
        }
        _ = Task.Run(async () =>
        {
            while (_listener.IsListening)
            {
                try
                {
                    var context = await _listener.GetContextAsync();
                    _ = Task.Run(() => HandleAsync(context, answer));
                }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
            }
        });
    }

    private int _atOnce;

    /// <summary>The most requests that were answered at the same time.</summary>
    public int Most { get; private set; }

    private async Task HandleAsync(HttpListenerContext context, Func<Asked, Answer> answer)
    {
        var counted = false;
        try
        {
            using var reader = new StreamReader(context.Request.InputStream);
            var asked = new Asked(context.Request.HttpMethod, context.Request.Url!.AbsolutePath, context.Request.Headers["Authorization"], await reader.ReadToEndAsync(), context.Request.Headers["Range"]);
            lock (_asked)
            {
                _asked.Add(asked);
                Most = Math.Max(Most, ++_atOnce);
                counted = true;
            }
            var a = answer(asked);
            var body = a.Body ?? [];
            var (from, to) = (0, body.Length);
            var ranged = false;
            if (asked.Range is { } range && a.Status == 200 && !a.NoRanges)
            {
                var ends = range[6..].Split('-');
                from = int.Parse(ends[0], System.Globalization.CultureInfo.InvariantCulture);
                if (ends[1].Length > 0) to = int.Parse(ends[1], System.Globalization.CultureInfo.InvariantCulture) + 1;
                ranged = true;
            }
            if (a.Delay > 0) await Task.Delay(a.Delay);
            context.Response.StatusCode = ranged ? 206 : a.Status;
            if (a.Location is not null) context.Response.Headers["Location"] = a.Location;
            var left = to - from;
            context.Response.ContentLength64 = left;
            lock (_asked)
            {
                _atOnce--;
                counted = false;
            }
            if (a.Cut >= 0)
            {
                await context.Response.OutputStream.WriteAsync(body.AsMemory(from, Math.Min(a.Cut, left)));
                await context.Response.OutputStream.FlushAsync();
                context.Response.Abort();
                return;
            }
            if (context.Response.StatusCode != 204) await context.Response.OutputStream.WriteAsync(body.AsMemory(from, left));
            context.Response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException or IOException) { }
        finally
        {
            if (counted) lock (_asked) _atOnce--;
        }
    }

    public string Url { get; private set; }

    public IReadOnlyList<Asked> Asked
    {
        get { lock (_asked) return _asked.ToList(); }
    }

    public void Dispose() => _listener.Close();
}

/// <summary>Instead of DPAPI: enough to see that the key on disk is not the key.</summary>
public sealed class Scrambled : IProtector
{
    public byte[] Protect(byte[] plain) => plain.Select(b => (byte)(b ^ 0x5a)).ToArray();
    public byte[] Unprotect(byte[] locked) => Protect(locked);
}

public sealed class FakeMachine : IMachine
{
    public long Card { get; set; } = 8188;
    public long Free { get; set; } = 100_000_000_000;
    public bool Runtime { get; set; } = true;
    public Task<long> CardMemoryAsync(CancellationToken ct) => Task.FromResult(Card);
    public long FreeBytes(string folder) => Free;
    public bool HasRuntime() => Runtime;
    public List<Drive> Fixed { get; } = [new(Path.GetPathRoot(Path.GetTempPath())!, 200L << 30), new("Q:\\", 10L << 30)];
    public IReadOnlyList<Drive> Drives() => Fixed;
}

public sealed class FakeScreen : IScreen
{
    private volatile bool _busy;
    public bool IsBusy { get => _busy; set => _busy = value; }
    public bool Busy() => _busy;
}

public sealed class FakeProcesses(Func<Command, Action<string>, CancellationToken, Task<int>> run) : IProcesses
{
    public List<Command> Commands { get; } = [];

    public Task<int> RunAsync(Command command, Action<string> line, CancellationToken ct)
    {
        lock (Commands) Commands.Add(command);
        return run(command, line, ct);
    }
}

public static class Wait
{
    public static async Task For(Func<bool> test)
    {
        for (var i = 0; i < 1000 && !test(); i++) await Task.Delay(10);
        Assert.True(test(), "waited ten seconds in vain");
    }
}
