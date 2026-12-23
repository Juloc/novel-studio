using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace NovelStudio.Speaker;

public enum ConnectResult { Connected, Denied, Failed, TimedOut }

/// <summary>
/// The connect protocol of the base from the asking side (docs/PROGRAM.md): a listener on 127.0.0.1 only, a state, a PKCE verifier, the
/// check of state and iss, and the exchange of the code. The random values and the hash are .NET's.
/// </summary>
public sealed class ConnectFlow(AppClient app, Texts texts, Log log)
{
    public const int FirstPort = 47800, LastPort = 48799;

    public TimeSpan Patience { get; init; } = TimeSpan.FromMinutes(10);

    public static int NewPort() => RandomNumberGenerator.GetInt32(FirstPort, LastPort + 1);

    private static string Random256() => Base64Url(RandomNumberGenerator.GetBytes(32));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The listener on the kept port; when that one is taken by somebody else, on a new one.</summary>
    public static (TcpListener Listener, int Port) Listen(int kept)
    {
        var port = kept is >= FirstPort and <= LastPort ? kept : NewPort();
        for (var tries = 0; ; tries++)
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            try
            {
                if (OperatingSystem.IsWindows()) listener.ExclusiveAddressUse = true;
                listener.Start();
                return (listener, port);
            }
            catch (SocketException) when (tries < 20)
            {
                listener.Stop();
                port = NewPort();
            }
        }
    }

    /// <summary>Opens the browser at the consent page and waits for it to come back. <paramref name="listener"/> is stopped when it returns.</summary>
    public async Task<(ConnectResult Result, string? Key)> RunAsync(TcpListener listener, string computer, Action<string> openBrowser, CancellationToken ct)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
        patience.CancelAfter(Patience);
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var returnTo = $"http://127.0.0.1:{port}/back";
            var state = Random256();
            var verifier = Random256();
            var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            log.Secret(verifier);
            var name = new string(computer.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or ' ').Take(40).ToArray());
            openBrowser($"{app.Origin}/settings/worker/connect?app={Uri.EscapeDataString($"Novel Studio ({name})")}&return={Uri.EscapeDataString(returnTo)}&want=speak&state={state}&code_challenge={challenge}&code_challenge_method=S256");

            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync(patience.Token);
                var (query, stream) = await ReadAsync(client, port, patience.Token);
                if (query is null) { await PageAsync(stream, 404, "Novel Studio", texts.PageNotHere, patience.Token); continue; }
                if (query.GetValueOrDefault("state") != state || query.GetValueOrDefault("iss") != app.Origin)
                {
                    log.Write("an answer with a wrong state or from a wrong app was refused");
                    await PageAsync(stream, 400, "Novel Studio", texts.PageNotHere, patience.Token);
                    continue;
                }
                if (query.ContainsKey("error"))
                {
                    await BackToAppAsync(stream, patience.Token);
                    return (ConnectResult.Denied, null);
                }
                string? key = null;
                if (query.GetValueOrDefault("code") is { Length: > 0 } code)
                {
                    log.Secret(code);
                    key = await app.ExchangeAsync(code, verifier, returnTo, patience.Token);
                }
                if (key is null) await PageAsync(stream, 200, texts.PageFailedHeading, texts.PageFailed, patience.Token);
                else await BackToAppAsync(stream, patience.Token);
                if (key is not null) log.Secret(key);
                return (key is null ? ConnectResult.Failed : ConnectResult.Connected, key);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (ConnectResult.TimedOut, null); }
        catch (Exception e) when (e is HttpRequestException or IOException or SocketException)
        {
            log.Write($"connecting failed: {e.GetType().Name}");
            return (ConnectResult.Failed, null);
        }
        finally { listener.Stop(); }
    }

    // the request line and headers of one browser request; a query only for GET /back addressed to this listener
    private static async Task<(Dictionary<string, string>? Query, NetworkStream Stream)> ReadAsync(TcpClient client, int port, CancellationToken ct)
    {
        var stream = client.GetStream();
        using var soon = CancellationTokenSource.CreateLinkedTokenSource(ct);
        soon.CancelAfter(TimeSpan.FromSeconds(5));
        var buffer = new byte[8192];
        var length = 0;
        var head = "";
        try
        {
            while (length < buffer.Length && !head.Contains("\r\n\r\n", StringComparison.Ordinal))
            {
                var n = await stream.ReadAsync(buffer.AsMemory(length), soon.Token);
                if (n == 0) break;
                length += n;
                head = Encoding.ASCII.GetString(buffer, 0, length);
            }
        }
        catch (Exception e) when (e is IOException || (e is OperationCanceledException && !ct.IsCancellationRequested)) { return (null, stream); }
        var lines = head.Split("\r\n");
        var first = lines[0].Split(' ');
        // a page of another origin that points its name at 127.0.0.1 sends its own name here
        if (first.Length != 3 || first[0] != "GET" || !first[1].StartsWith("/back?", StringComparison.Ordinal) || !lines.Contains($"Host: 127.0.0.1:{port}", StringComparer.OrdinalIgnoreCase)) return (null, stream);
        var query = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in first[1][6..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var at = part.IndexOf('=', StringComparison.Ordinal);
            if (at > 0 && !query.TryAdd(Uri.UnescapeDataString(part[..at]), Uri.UnescapeDataString(part[(at + 1)..].Replace('+', ' ')))) return (null, stream);
        }
        return (query, stream);
    }

    // the browser goes on to the app's own page: the address comes from what the program knows, never from the request
    private Task BackToAppAsync(NetworkStream stream, CancellationToken ct) =>
        SendAsync(stream, "303 See Other", $"Location: {app.Origin}/settings/worker\r\n", "", ct);

    // a page of our own, in the look of the window: inline style, no script, nothing from outside
    private Task PageAsync(NetworkStream stream, int status, string heading, string sentence, CancellationToken ct)
    {
        static string H(string text) => WebUtility.HtmlEncode(text);
        var page = $$$"""
            <!DOCTYPE html><html lang="{{{(texts.German ? "de" : "en")}}}"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta name="color-scheme" content="light dark"><title>Novel Studio</title>
            <style>
            body{margin:0;min-height:100vh;display:grid;place-items:center;padding:20px;box-sizing:border-box;font:15px/1.45 "Segoe UI Variable Text","Segoe UI",system-ui,sans-serif;background:#f6e5d1;color:#1a0f03}
            main{box-sizing:border-box;width:min(420px,100%);padding:26px 24px;border-radius:24px;background:#fff;box-shadow:0 14px 30px -18px #7d47006b,0 2px 6px -3px #7d47002e;display:grid;gap:14px;justify-items:center;text-align:center}
            h1{margin:0;font-size:23px;letter-spacing:-.02em}p{margin:0;color:#564430}
            a{display:inline-flex;align-items:center;min-height:42px;padding:0 20px;border-radius:99px;background:#e0a458;color:#000;font-weight:600;text-decoration:none;box-shadow:inset 0 1px 0 #ffffff38,inset 0 -1.5px 0 #c2883a,0 8px 18px -9px #bf8537b2}
            a:focus-visible{outline:2px solid #895200;outline-offset:2px}
            @media(prefers-color-scheme:dark){body{background:#070503;color:#f9f4ef}main{background:#17120b;box-shadow:0 0 0 1px #ffffff12,0 4px 0 #0000008c}p{color:#d7c8b6}a:focus-visible{outline-color:#f4b76b}}
            </style><main><h1>{{{H(heading)}}}</h1><p>{{{H(sentence)}}}</p><a href="{{{H(app.Origin)}}}/settings/worker">{{{H(texts.PageBack)}}}</a></main>
            """;
        return SendAsync(stream, $"{status} {(status == 200 ? "OK" : "Error")}", "Content-Type: text/html; charset=utf-8\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'\r\n", page, ct);
    }

    private static async Task SendAsync(NetworkStream stream, string status, string headers, string body, CancellationToken ct)
    {
        var page = Encoding.UTF8.GetBytes(body);
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\n{headers}Content-Length: {page.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n");
        try
        {
            await stream.WriteAsync(head, ct);
            await stream.WriteAsync(page, ct);
        }
        catch (IOException) { /* the browser went away */ }
    }
}
