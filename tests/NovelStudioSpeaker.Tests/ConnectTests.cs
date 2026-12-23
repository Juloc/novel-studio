using System.Net;
using System.Text.Json.Nodes;

namespace NovelStudio.Speaker.Tests;

public class ConnectTests : IDisposable
{
    private readonly Temp _temp = new();
    private readonly HttpClient _browser = new(new HttpClientHandler { AllowAutoRedirect = false });
    private Func<Asked, Answer> _exchange = _ => Answer.Json("""{"appId":"x","scopes":["speak"],"key":"cak_secretsecretsecretsecret","base":"b"}""");
    private readonly FakeServer _app;
    private readonly Log _log;

    public ConnectTests()
    {
        _app = new FakeServer(a => a.Path == "/api/connect/token" ? _exchange(a) : new Answer(404));
        _log = new Log(_temp.Path);
    }

    public void Dispose()
    {
        _app.Dispose();
        _browser.Dispose();
        _temp.Dispose();
    }

    private sealed record Opened(Task<(ConnectResult Result, string? Key)> Flow, Dictionary<string, string> Query, Uri Url);

    private async Task<Opened> OpenAsync(TimeSpan? patience = null)
    {
        var url = new TaskCompletionSource<string>();
        var flow = new ConnectFlow(new AppClient(_app.Url), new Texts(false), _log) { Patience = patience ?? TimeSpan.FromSeconds(30) };
        var (listener, _) = ConnectFlow.Listen(0);
        var running = flow.RunAsync(listener, "My-PC", url.SetResult, CancellationToken.None);
        var opened = new Uri(await url.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        var query = opened.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        return new Opened(running, query, opened);
    }

    private Task<HttpResponseMessage> BackAsync(Opened o, string query) => _browser.GetAsync($"{o.Query["return"]}?{query}");

    // inline style and no script, a way back to the app
    private async Task OurPageAsync(HttpResponseMessage page)
    {
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("<style>", html);
        Assert.DoesNotContain("<script", html);
        Assert.Contains("prefers-color-scheme:dark", html);
        Assert.Contains($"href=\"{_app.Url}/settings/worker\"", html);
        Assert.Contains("default-src 'none'", page.Content.Headers.TryGetValues("Content-Security-Policy", out var p) ? p.First() : page.Headers.GetValues("Content-Security-Policy").First());
    }

    private string Good(Opened o) => $"code=thecode123456789012345&state={o.Query["state"]}&iss={Uri.EscapeDataString(_app.Url)}";

    [Fact]
    public async Task The_browser_is_opened_at_the_apps_page_and_the_code_becomes_a_key()
    {
        var o = await OpenAsync();
        Assert.StartsWith(_app.Url + "/settings/worker/connect?", o.Url.AbsoluteUri);
        Assert.Equal("speak", o.Query["want"]);
        Assert.Equal("Novel Studio (My-PC)", o.Query["app"]);
        Assert.Equal("S256", o.Query["code_challenge_method"]);
        var back = new Uri(o.Query["return"]);
        Assert.Equal(("127.0.0.1", "/back"), (back.Host, back.AbsolutePath));
        Assert.InRange(back.Port, ConnectFlow.FirstPort, ConnectFlow.LastPort);
        Assert.DoesNotContain("client_id", o.Url.Query);
        Assert.DoesNotContain("newKey", o.Url.Query);

        var page = await BackAsync(o, Good(o));
        Assert.Equal(HttpStatusCode.SeeOther, page.StatusCode);
        Assert.Equal(_app.Url + "/settings/worker", page.Headers.Location!.OriginalString);
        var (result, key) = await o.Flow;
        Assert.Equal((ConnectResult.Connected, "cak_secretsecretsecretsecret"), (result, key));

        var exchange = JsonNode.Parse(_app.Asked.Single().Body)!;
        Assert.Equal("thecode123456789012345", exchange["code"]!.ToString());
        Assert.Equal(o.Query["return"], exchange["return"]!.ToString());
        var verifier = exchange["code_verifier"]!.ToString();
        var challenge = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal(o.Query["code_challenge"], challenge);

        // the listener is gone: a second answer reaches nobody
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => BackAsync(o, Good(o)));
    }

    [Fact]
    public async Task A_wrong_state_or_iss_is_refused_and_the_wait_goes_on()
    {
        var o = await OpenAsync();
        var iss = Uri.EscapeDataString(_app.Url);
        var refused = await BackAsync(o, $"code=x&state=wrongwrongwrongwrongwrong&iss={iss}");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Null(refused.Headers.Location);
        await OurPageAsync(refused);
        Assert.Equal(HttpStatusCode.BadRequest, (await BackAsync(o, $"code=x&state={o.Query["state"]}&iss=https%3A%2F%2Fother.example.com")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await BackAsync(o, $"code=x&state={o.Query["state"]}")).StatusCode);
        // a parameter twice is no answer
        Assert.Equal(HttpStatusCode.NotFound, (await BackAsync(o, $"code=x&state={o.Query["state"]}&state={o.Query["state"]}&iss={iss}")).StatusCode);
        Assert.Empty(_app.Asked);
        Assert.False(o.Flow.IsCompleted);
        await BackAsync(o, Good(o));
        Assert.Equal(ConnectResult.Connected, (await o.Flow).Result);
    }

    [Fact]
    public async Task A_request_under_another_host_name_is_not_answered()
    {
        var o = await OpenAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{o.Query["return"]}?{Good(o)}");
        request.Headers.Host = "evil.example.com";
        Assert.Equal(HttpStatusCode.NotFound, (await _browser.SendAsync(request)).StatusCode);
        Assert.False(o.Flow.IsCompleted);
        await BackAsync(o, Good(o));
        await o.Flow;
    }

    [Fact]
    public async Task Access_denied_ends_it_without_a_key()
    {
        var o = await OpenAsync();
        // nothing of the request ends up in the address the browser goes to
        var page = await BackAsync(o, $"error=access_denied&state={o.Query["state"]}&iss={Uri.EscapeDataString(_app.Url)}&return=https%3A%2F%2Fevil.example.com&location=x%0d%0aSet-Cookie:%20a");
        Assert.Equal(HttpStatusCode.SeeOther, page.StatusCode);
        Assert.Equal(_app.Url + "/settings/worker", page.Headers.Location!.OriginalString);
        Assert.False(page.Headers.Contains("Set-Cookie"));
        Assert.Equal((ConnectResult.Denied, null), await o.Flow);
        Assert.Empty(_app.Asked);
    }

    [Fact]
    public async Task A_redirect_at_the_exchange_is_not_followed()
    {
        _exchange = _ => new Answer(307, Location: _app.Url + "/elsewhere");
        var o = await OpenAsync();
        var page = await BackAsync(o, Good(o));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Null(page.Headers.Location);
        await OurPageAsync(page);
        Assert.Equal(ConnectResult.Failed, (await o.Flow).Result);
        Assert.Equal("/api/connect/token", Assert.Single(_app.Asked).Path);
    }

    [Fact]
    public async Task It_stops_waiting_after_a_while()
    {
        var o = await OpenAsync(TimeSpan.FromMilliseconds(200));
        Assert.Equal(ConnectResult.TimedOut, (await o.Flow).Result);
    }

    [Fact]
    public async Task The_log_holds_no_secret()
    {
        var o = await OpenAsync();
        await BackAsync(o, Good(o));
        var (_, key) = await o.Flow;
        var verifier = JsonNode.Parse(_app.Asked.Single().Body)!["code_verifier"]!.ToString();
        _log.Write($"worker: something with {key} and {verifier} and thecode123456789012345");
        _log.Write("Authorization: Bearer abcdefgh ?code=abc123&state=zzz cak_otherkey");
        var written = File.ReadAllText(_log.File);
        foreach (var secret in new[] { key!, verifier, "thecode123456789012345", "abcdefgh", "abc123", "zzz", "cak_otherkey" }) Assert.DoesNotContain(secret, written);
    }

    [Fact]
    public void The_log_turns_over()
    {
        var log = new Log(_temp.Path, most: 200);
        for (var i = 0; i < 20; i++) log.Write("a line that is long enough to fill the file soon");
        Assert.True(File.Exists(Path.Combine(_temp.Path, "speaker.1.log")));
        Assert.True(new FileInfo(log.File).Length < 400);
    }

    [Fact]
    public void The_key_is_not_on_disk_as_it_is()
    {
        var store = new KeyStore(_temp.Folders.KeyFile, new Scrambled());
        store.Write("cak_abcdefghij");
        Assert.DoesNotContain("cak_abcdefghij", File.ReadAllText(_temp.Folders.KeyFile));
        Assert.Equal("cak_abcdefghij", store.Read());
        store.Forget();
        Assert.Null(store.Read());
    }
}
