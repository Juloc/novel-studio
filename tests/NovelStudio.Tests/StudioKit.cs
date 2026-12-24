using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NovelStudio.Studio;

namespace NovelStudio.Tests;

/// <summary>A stand-in for the AI: it knows the two made-up figures, names Mira for every piece and is unsure about thoughts at first.</summary>
internal sealed partial class StandInAi : IChapterAi
{
    public List<string> Purposes { get; } = [];
    public bool Stopped { get; set; }
    public bool UsedUp { get; set; }

    /// <summary>What the figures step is answered with.</summary>
    public string Figures { get; set; } = """{"new":[{"name":"Mira","sex":"female","age":"adult","voice":"warm"},{"name":"Kael","sex":"male","age":"old","voice":"rough"}]}""";

    /// <summary>What the stand-in "translates": the line number (0 and -1: the titles) to the German text. A line that is not here is left out of the answer.</summary>
    public Dictionary<int, string> German { get; } = [];
    public List<string> Translations { get; } = [];

    public ValueTask<Result<Guid>> StartAsync(SqlTx tx, Guid person, int calls, CancellationToken ct) => ValueTask.FromResult<Result<Guid>>(Guid.NewGuid());

    public Task FinishAsync(Guid order, CancellationToken ct) => Task.CompletedTask;

    [GeneratedRegex(@"Asked pieces: ([0-9, ]+)")]
    private static partial Regex Asked();

    [GeneratedRegex(@"^\[([0-9]+)\] ", RegexOptions.Multiline)]
    private static partial Regex Numbered();

    public Task<Result<string>> AskAsync(Guid order, string purpose, string system, string text, CancellationToken ct, int maxTokens = ChapterAi.AnswerTokens)
    {
        Purposes.Add(purpose);
        if (UsedUp) throw new JobLaterException(DateTimeOffset.UtcNow.AddHours(1));
        if (Stopped) return Task.FromResult<Result<string>>(AiCodes.OrderStoppedError());
        if (purpose == ChapterAi.TranslatePurpose)
        {
            Translations.Add(text);
            var numbers = Numbered().Matches(text).Select(m => int.Parse(m.Groups[1].Value)).ToList();
            if (text.Contains("line 0 (title")) numbers.Add(0);
            if (text.Contains("line -1 (name")) numbers.Add(-1);
            return Task.FromResult<Result<string>>(System.Text.Json.JsonSerializer.Serialize(numbers.Where(German.ContainsKey).Select(n => new object[] { n, German[n] })));
        }
        if (purpose == ChapterAi.FiguresPurpose)
            return Task.FromResult<Result<string>>(Figures);
        var alone = Asked().Match(text).Groups[1].Value.Split(',').Length == 1;
        var labels = Asked().Match(text).Groups[1].Value.Split(',', StringSplitOptions.TrimEntries).Select(n =>
        {
            var thought = text.Contains($"[{n}] thought");
            return $"[{n},1,\"{(thought ? "afraid" : "glad")}\",{(thought && !alone ? "false" : "true")}]";
        });
        return Task.FromResult<Result<string>>("[" + string.Join(",", labels) + "]");
    }
}

/// <summary>The app with a member who owns the chapters, an administrator, a connected program and helpers to run the jobs and to call services as a person.</summary>
internal sealed class StudioKit : IAsyncDisposable
{
    public const string Text = "Der Morgen war grau.\n„Komm“, sagte Mira, „jetzt.“\n‚Ob er wohl kommt?‘\n***\nKael rief: »Warte!«\n";

    public AppKit App { get; private set; } = null!;
    public (Guid Id, string Token) Owner { get; private set; }
    public (Guid Id, string Token) Admin { get; private set; }
    public string Key { get; private set; } = "";

    /// <summary>What the stand-in worker translates a line with: its number and its source text to the answer. Null: the line is left out.</summary>
    public Func<int, string, string?> Translate { get; set; } = (number, _) => "Zeile " + number + ".";

    /// <summary>The pitch the stand-in worker hears in a clip: from the input of the task, the place of the clip in it and its seed.</summary>
    public Func<JsonElement, int, int, double> ClipPitch { get; set; } = (_, i, _) => 100.0 + 40 * i;

    /// <summary>The inputs of the clip and speak tasks the stand-in worker did, in order.</summary>
    public List<JsonElement> Inputs { get; } = [];

    /// <param name="wait">The owner's switch "wait at new figures" (on for a real person): off here, so that a chapter goes through by itself.</param>
    /// <param name="claude">The owner translates with Claude; else with the PC, as a person who chose nothing does.</param>
    public static async Task<StudioKit> StartAsync(IChapterAi? ai = null, SpeakerProgram? program = null, bool wait = false, bool claude = false)
    {
        var app = await AppKit.StartAsync(background: false, services: s => { if (ai is not null) s.TryAddSingleton(ai); if (program is not null) s.TryAddSingleton(program); });
        var kit = new StudioKit { App = app, Owner = await app.AddPersonAsync("Test Owner", "member"), Admin = await app.AddPersonAsync("Test Admin", "admin") };
        kit.Key = (await kit.ConnectAsync(47800)).Key;
        if (!wait) await kit.SqlAsync("insert into user_settings (user_id, key, value) values ($1, $2, 'false')", kit.Owner.Id, Words.WaitSetting);
        if (claude) await kit.SqlAsync("insert into user_settings (user_id, key, value) values ($1, $2, '\"claude\"')", kit.Owner.Id, Words.TranslateSetting);
        return kit;
    }

    /// <summary>A connected program as base's connect leaves it: a row with the hash of a key and the rights it holds (the whole flow has a test of its own).</summary>
    public async Task<(Guid Id, string Key)> ConnectAsync(int port, string scope = Speakers.Scope)
    {
        var (id, key, origin) = (Ids.New(), ConnectRules.NewKey(), "http://127.0.0.1:" + port);
        await SqlAsync("insert into connected_apps (id, origin, name, return_uri, scopes, key_hash, granted_by, linked_at) values ($1, $2, 'Novel Studio (PC)', $3, $4, $5, $6, now())",
            id, origin, origin + "/back", new[] { scope }, ConnectRules.Hash(key), Admin.Id);
        return (id, key);
    }

    public T Service<T>() where T : notnull => App.App.Services.GetRequiredService<T>();

    public async Task<Result<TOut>> AsAsync<TIn, TOut>(string token, Service<TIn, TOut> service, TIn input)
    {
        await using var requests = App.App.Services.CreateAsyncScope();
        var scope = requests.ServiceProvider.GetRequiredService<RequestScope>();
        scope.Enter();
        await scope.ResolveCallerAsync(token, TestContext.Current.CancellationToken);
        return await scope.Run(service, input, TestContext.Current.CancellationToken);
    }

    public async Task<Guid> CreateAsync(string text = Text) =>
        (await AsAsync(Owner.Token, Service<CreateChapter>(), new NewChapter("Kapitel 1", text, StoryTitle: "Die Brücke"))).Value;

    public async Task RunJobsAsync()
    {
        var jobs = Service<JobWorker>();
        while (await jobs.RunOnceAsync(TestContext.Current.CancellationToken)) { }
    }

    public async Task<ChapterView> ReadAsync(Guid chapter) => (await AsAsync(Owner.Token, Service<ReadChapter>(), chapter)).Value;

    public async Task<IReadOnlyList<PieceView>> PiecesAsync(Guid chapter) => (await AsAsync(Owner.Token, Service<ReadPieces>(), new PiecesQuery(chapter))).Value;

    public async Task<T?> SqlAsync<T>(string sql, params object[] args) => await App.Data.ScalarAsync<T>(sql, TestContext.Current.CancellationToken, args);

    public Task<int> SqlAsync(string sql, params object[] args) => App.Data.ExecAsync(sql, TestContext.Current.CancellationToken, args);

    public async Task<HttpResponseMessage> DoorAsync(HttpMethod method, string path, HttpContent? content = null, string? key = null)
    {
        var request = new HttpRequestMessage(method, WorkerDoor.Prefix + path) { Content = content };
        if ((key ?? Key).Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key ?? Key);
        return await App.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public Task<HttpResponseMessage> TakeAsync(string? key = null) => DoorAsync(HttpMethod.Post, "/tasks/take", JsonContent.Create(new { kinds = Words.TaskKinds, worker = "test" }), key);

    public static HttpContent Audio(bool mix, int length = 16)
    {
        var bytes = new byte[length];
        (mix ? "\0\0\0\u0018ftyp"u8 : "fLaC"u8).CopyTo(bytes);
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mix ? "audio/mp4" : "audio/flac");
        return content;
    }

    /// <summary>A worker that does every task with made-up files and numbers; returns the kinds in the order it got them.</summary>
    public async Task<List<string>> WorkAsync(Func<string, JsonElement, bool>? only = null, int most = int.MaxValue)
    {
        var done = new List<string>();
        while (done.Count < most)
        {
            var response = await TakeAsync();
            if (response.StatusCode == HttpStatusCode.NoContent) return done;
            response.EnsureSuccessStatusCode();
            var task = await response.Content.ReadFromJsonAsync<JsonElement>();
            var (id, kind, input) = (task.GetProperty("id").GetGuid(), task.GetProperty("kind").GetString()!, task.GetProperty("input"));
            done.Add(kind);
            if (kind is "clip" or "speak") Inputs.Add(input.Clone());
            Assert.Equal(HttpStatusCode.NoContent, (await DoorAsync(HttpMethod.Post, $"/tasks/{id}/alive")).StatusCode);
            object output;
            async Task Put(string name) => Assert.Equal(HttpStatusCode.NoContent, (await DoorAsync(HttpMethod.Put, $"/tasks/{id}/files/{name}", Audio(kind == "mix"))).StatusCode);
            switch (kind)
            {
                case "translate":
                    output = new { lines = input.GetProperty("lines").EnumerateArray().Select(l => (N: l.GetProperty("n").GetInt32(), Text: l.GetProperty("text").GetString()!))
                        .Select(l => new { n = l.N, text = Translate(l.N, l.Text) }).Where(l => l.text is not null).ToList() };
                    break;
                case "clip":
                    var seeds = input.GetProperty("seeds").EnumerateArray().Select(s => s.GetInt32()).ToList();
                    foreach (var seed in seeds) await Put($"clip-{seed}");
                    output = new { clips = seeds.Select((s, i) => new { seed = s, file = $"clip-{s}", seconds = 6.0, pitch = ClipPitch(input, i, s), cut = false, words = 1.0 }) };
                    break;
                case "speak":
                    var lines = input.GetProperty("lines").EnumerateArray().ToList();
                    foreach (var line in lines)
                    {
                        var clip = await DoorAsync(HttpMethod.Get, "/sounds/" + line.GetProperty("clip").GetString());
                        Assert.Equal("audio/flac", clip.Content.Headers.ContentType!.MediaType);
                        await Put("line-" + line.GetProperty("id").GetString());
                    }
                    output = new { lines = lines.Select(l => new { id = l.GetProperty("id").GetString(), file = "line-" + l.GetProperty("id").GetString(), seconds = 2.0, words = 1.0, heard = l.GetProperty("text").GetString(), tries = 1 }) };
                    break;
                default:
                    var count = input.GetProperty("items").GetArrayLength();
                    await Put("play");
                    output = new { file = "play", seconds = count * 2.0, starts = Enumerable.Range(0, count).Select(i => i * 2.0) };
                    break;
            }
            var finished = await DoorAsync(HttpMethod.Post, $"/tasks/{id}/done", JsonContent.Create(new { output }));
            Assert.Equal(HttpStatusCode.NoContent, finished.StatusCode);
        }
        return done;
    }

    public async ValueTask DisposeAsync() => await App.DisposeAsync();
}
