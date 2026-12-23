using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NovelStudio.Speaker;

/// <summary>The app does not take the key (401): nothing is asked any more until somebody connects again.</summary>
public sealed class RefusedException : Exception;

public sealed record ProgramOffer(string Version, string Sha256, long Size);

/// <summary>
/// A chapter of <c>GET /now</c>: <see cref="Done"/> and <see cref="Total"/> count sentences. Another person's chapter is not <see cref="Own"/>: it has no names, no id and no text.
/// An older app says nothing of the rest.
/// </summary>
public sealed record NowChapter(string Novel, string Chapter, int Done, int Total)
{
    public Guid? Id { get; init; }
    public bool Own { get; init; } = true;
    /// <summary><c>translating</c>, <c>voices</c>, <c>speaking</c> or <c>mixing</c>; while translating the numbers count lines. Of a chapter that waits next only <c>translating</c> is told.</summary>
    public string Step { get; init; } = "speaking";
    /// <summary>The PC translates or translated this chapter.</summary>
    public bool Translation { get; init; }
    public int VoicesDone { get; init; }
    public int VoicesTotal { get; init; }
    /// <summary>Who speaks the sentence <see cref="Number"/>; null for the narrator.</summary>
    public string? Figure { get; init; }
    public string? Text { get; init; }
    public int? Number { get; init; }
    /// <summary>Seconds; null while the app does not know the pace.</summary>
    public long? Left { get; init; }
}

public sealed record NowState(NowChapter? Current, IReadOnlyList<NowChapter> Next);

/// <summary>What the program says to its app. No redirect is ever followed: it would carry the key or the code somewhere else.</summary>
public sealed class AppClient : IDisposable
{
    private readonly HttpClient _http;
    private volatile string? _refused;

    public AppClient(string address, HttpMessageHandler? handler = null)
    {
        Origin = address;
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = new Uri(address), Timeout = TimeSpan.FromMinutes(30) };
    }

    public string Origin { get; }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? key, JsonNode? body, CancellationToken ct, HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        if (key is not null && key == _refused) throw new RefusedException();       // once is enough: the app counts wrong keys per address
        using var request = new HttpRequestMessage(method, path);
        if (key is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        if (body is not null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        var response = await _http.SendAsync(request, completion, ct);
        if (key is not null && response.StatusCode == HttpStatusCode.Unauthorized)
        {
            response.Dispose();
            _refused = key;
            throw new RefusedException();
        }
        return response;
    }

    /// <summary>The code for a key; null when the app says no or answers something else (a redirect too).</summary>
    public async Task<string?> ExchangeAsync(string code, string verifier, string returnTo, CancellationToken ct)
    {
        var body = new JsonObject { ["code"] = code, ["code_verifier"] = verifier, ["return"] = returnTo };
        using var response = await SendAsync(HttpMethod.Post, "/api/connect/token", null, body, ct);
        if (response.StatusCode != HttpStatusCode.OK) return null;
        try
        {
            var key = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))?["key"]?.GetValue<string>();
            return key is { Length: > 0 and <= 200 } && key.All(c => c is > ' ' and < '\u007f') ? key : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>What the program does now. An app that does not know the path or a value says so and that is all.</summary>
    public async Task StateAsync(string key, string name, string version, string phase, string? step = null, long? done = null, long? total = null, string? code = null, CancellationToken ct = default, SetupProgress? setup = null)
    {
        var body = new JsonObject { ["name"] = name, ["version"] = version, ["phase"] = phase };
        if (step is not null) body["step"] = step;
        if (done is not null) body["done"] = done;
        if (total is not null) body["total"] = total;
        if (code is not null) body["code"] = code;
        if (setup is not null)
        {
            static JsonObject Of(Amount a) => new() { ["done"] = Math.Clamp(a.Done, 0, a.Total), ["total"] = a.Total };
            body["parts"] = new JsonObject { ["libraries"] = Of(setup.Parts.Libraries), ["install"] = Of(setup.Parts.Install), ["models"] = Of(setup.Parts.Models) };
            body["percent"] = setup.Percent;
            if (setup.Speed is not null) body["speed"] = setup.Speed;
            if (setup.Left is not null) body["left"] = setup.Left;
        }
        (await SendAsync(HttpMethod.Post, "/api/worker/v1/state", key, body, ct)).Dispose();
    }

    /// <summary>What is spoken, for the window; null when the app does not know the path (an older one) or answers something else.</summary>
    public async Task<NowState?> NowAsync(string key, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, "/api/worker/v1/now", key, null, ct);
        if (response.StatusCode != HttpStatusCode.OK) return null;
        try
        {
            if (JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) is not JsonObject node) return null;
            static NowChapter? Read(JsonNode? c) => c is JsonObject o
                ? new(Cut(o["novel"]), Cut(o["chapter"]), o["done"]?.GetValue<int>() ?? 0, o["total"]?.GetValue<int>() ?? 0)
                {
                    Id = Guid.TryParse(o["id"]?.ToString(), out var id) ? id : null,
                    Own = o["own"]?.GetValue<bool>() ?? true,
                    Step = o["step"]?.ToString() ?? "speaking",
                    Translation = o["translation"]?.GetValue<bool>() ?? false,
                    VoicesDone = o["voices"]?["done"]?.GetValue<int>() ?? 0,
                    VoicesTotal = o["voices"]?["total"]?.GetValue<int>() ?? 0,
                    Figure = o["figure"] is { } figure ? Cut(figure) : null,
                    Text = o["text"] is { } text ? Cut(text, 300) : null,
                    Number = o["number"]?.GetValue<int>(),
                    Left = o["left"]?.GetValue<long>(),
                } : null;
            static string Cut(JsonNode? n, int most = 120) => n?.ToString() is { } t ? (t.Length > most ? t[..most] : t) : "";
            return new NowState(Read(node["current"]), (node["next"] as JsonArray)?.Select(Read).OfType<NowChapter>().Take(8).ToList() ?? []);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    /// <summary>"Speak this now". False when the app says no: the chapter is not there any more, or the app is an older one.</summary>
    public async Task<bool> FirstAsync(string key, Guid chapter, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Post, "/api/worker/v1/first", key, new JsonObject { ["chapter"] = chapter.ToString() }, ct);
        return response.StatusCode == HttpStatusCode.NoContent;
    }

    /// <summary>The program the app carries, or null when it has none.</summary>
    public async Task<ProgramOffer?> ProgramAsync(string key, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, "/api/worker/v1/program", key, null, ct);
        if (response.StatusCode != HttpStatusCode.OK) return null;
        try
        {
            var node = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct));
            return node?["version"]?.GetValue<string>() is { } version && node["sha256"]?.GetValue<string>() is { Length: 64 } sha && node["size"]?.GetValue<long>() is > 0 and < 1_000_000_000 and var size
                ? new ProgramOffer(version, sha.ToLowerInvariant(), size) : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    public async Task<bool> ProgramFileAsync(string key, Stream into, long most, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, "/api/worker/v1/program/file", key, null, ct, HttpCompletionOption.ResponseHeadersRead);
        if (response.StatusCode != HttpStatusCode.OK) return false;
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[1 << 16];
        long read = 0;
        for (int n; (n = await source.ReadAsync(buffer, ct)) > 0;)
        {
            if ((read += n) > most) return false;
            await into.WriteAsync(buffer.AsMemory(0, n), ct);
        }
        return read == most;
    }

    /// <summary>The program takes its own key back.</summary>
    public async Task UnlinkAsync(string key, CancellationToken ct)
    {
        try { (await SendAsync(HttpMethod.Delete, "/api/connect/me", key, null, ct)).Dispose(); }
        catch (RefusedException) { /* already gone */ }
    }

    public void Dispose() => _http.Dispose();
}
