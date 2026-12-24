using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NovelStudio.Studio;

namespace NovelStudio.Tests;

/// <summary>A chapter in another language translated by the program on the person's PC, and the switch to Claude, with a real database and a stand-in worker. Invented text only.</summary>
public sealed class PcTranslateFlowTests
{
    private const string Japanese = "灰色の橋\n\n朝は灰色だった。\n「来て」とミラは言った。「今すぐ」\n***\n「待って！」\n";

    private static readonly Dictionary<string, string> German = new()
    {
        ["灰色の橋"] = "Die graue Brücke.",
        ["朝は灰色だった。"] = "Der Morgen war grau.",
        ["「来て」とミラは言った。「今すぐ」"] = "\"Komm\", sagte Mira. \"Jetzt sofort.\"",
        ["「待って！」"] = "\"Warte!\", rief Kael.",
    };

    private static async Task<StudioKit> StartAsync(IChapterAi? ai = null)
    {
        var kit = await StudioKit.StartAsync(ai ?? new StandInAi());
        kit.Translate = (_, source) => German.GetValueOrDefault(source);
        return kit;
    }

    private static async Task<Guid> PasteAsync(StudioKit kit, string text = Japanese) =>
        (await kit.AsAsync(kit.Owner.Token, kit.Service<CreateChapter>(), new NewChapter("", text))).Value;

    private static async Task<JsonElement> TakeAsync(StudioKit kit)
    {
        var response = await kit.TakeAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<HttpStatusCode> FailAsync(StudioKit kit, JsonElement task) =>
        (await kit.DoorAsync(HttpMethod.Post, $"/tasks/{task.GetProperty("id").GetGuid()}/failed", JsonContent.Create(new { code = "translator", message = "made up" }))).StatusCode;

    private static Task<long> TasksAsync(StudioKit kit) => kit.SqlAsync<long>("select count(*) from worker_tasks where kind = 'translate'");

    [Fact]
    public async Task With_nothing_chosen_the_PC_translates_and_the_AI_is_not_asked()
    {
        var ai = new StandInAi();
        await using var kit = await StartAsync(ai);
        var chapter = await PasteAsync(kit);
        await kit.RunJobsAsync();
        var waiting = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Translating, Words.ByPc, false, 4, 0), (waiting.State, waiting.TranslateBy, waiting.HasOriginal, waiting.ToTranslate, waiting.Translated));
        Assert.Empty(ai.Purposes);
        await kit.RunJobsAsync();          // run again: nothing is made twice
        Assert.Equal(1L, await TasksAsync(kit));

        // a program that does not ask for the kind is not disturbed
        var older = await kit.DoorAsync(HttpMethod.Post, "/tasks/take", JsonContent.Create(new { kinds = new[] { "clip", "speak", "mix" }, worker = "older" }));
        Assert.Equal(HttpStatusCode.NoContent, older.StatusCode);

        var task = await TakeAsync(kit);
        var input = task.GetProperty("input");
        Assert.Equal(("translate", "ja", "de"), (task.GetProperty("kind").GetString(), input.GetProperty("source").GetString(), input.GetProperty("target").GetString()));
        // the titles from the text first, then the lines with their numbers
        Assert.Equal([0, -1, 1, 3, 4, 6], input.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("n").GetInt32()));
        await kit.SqlAsync("update worker_tasks set lease_until = now() - interval '1 minute'");

        Assert.Contains(Words.Translate, await kit.WorkAsync(most: 1));
        await kit.RunJobsAsync();
        await kit.WorkAsync();
        var view = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Done, "Die graue Brücke", "Die graue Brücke", Words.ByPc, true, true), (view.State, view.Title, view.StoryTitle, view.TranslateBy, view.HasOriginal, view.CanUseClaude));
        Assert.DoesNotContain(ChapterAi.TranslatePurpose, ai.Purposes);
        Assert.Equal("Die graue Brücke.\n\nDer Morgen war grau.\n„Komm“, sagte Mira. „Jetzt sofort.“\n***\n„Warte!“",
            (await kit.SqlAsync<string>("select body from chapters where id = $1", chapter))!.TrimEnd());
        Assert.Equal(Japanese.TrimEnd(), (await kit.SqlAsync<string>("select source from chapters where id = $1", chapter))!.TrimEnd());
    }

    [Fact]
    public async Task What_cannot_be_kept_is_asked_again_alone_and_fails_the_chapter_the_third_time()
    {
        await using var kit = await StartAsync();
        kit.Translate = (_, source) => source == "朝は灰色だった。" ? "Der 朝 war grau." : German.GetValueOrDefault(source);
        var chapter = await PasteAsync(kit);
        await kit.RunJobsAsync();

        await kit.WorkAsync(most: 1);
        Assert.Equal(1L, await TasksAsync(kit));
        Assert.Equal(3, (await kit.ReadAsync(chapter)).Translated);
        var again = (await TakeAsync(kit)).GetProperty("input").GetProperty("lines");
        Assert.Equal([3], again.EnumerateArray().Select(l => l.GetProperty("n").GetInt32()));
        await kit.SqlAsync("update worker_tasks set lease_until = now() - interval '1 minute'");

        Assert.Equal(2, (await kit.WorkAsync()).Count);
        var failed = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Failed, TranslateJob.Failure, 0, true), (failed.State, failed.Error, failed.Pieces, failed.CanUseClaude));
        Assert.Equal(0L, await TasksAsync(kit));

        // "try again" asks the PC only for what is still missing
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<RetryChapter>(), chapter)).Ok);
        await kit.RunJobsAsync();
        var retried = (await TakeAsync(kit)).GetProperty("input").GetProperty("lines");
        Assert.Equal([3], retried.EnumerateArray().Select(l => l.GetProperty("n").GetInt32()));
    }

    [Fact]
    public async Task A_task_the_PC_cannot_do_is_tried_three_times()
    {
        await using var kit = await StartAsync();
        var chapter = await PasteAsync(kit);
        await kit.RunJobsAsync();
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(Words.Translating, (await kit.ReadAsync(chapter)).State);
            Assert.Equal(HttpStatusCode.NoContent, await FailAsync(kit, await TakeAsync(kit)));
        }
        var view = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Failed, TranslateJob.Failure), (view.State, view.Error));
        Assert.Equal(0L, await TasksAsync(kit));
    }

    [Fact]
    public async Task While_the_chapter_waits_for_the_PC_it_can_go_to_Claude()
    {
        var ai = new StandInAi();
        (ai.German[0], ai.German[-1], ai.German[1], ai.German[3], ai.German[4], ai.German[6]) = ("Von Claude", "Claudes Brücke", "Brücke", "Morgen.", "„Komm.“", "„Warte!“");
        await using var kit = await StartAsync(ai);
        var chapter = await PasteAsync(kit);
        await kit.RunJobsAsync();
        var held = await TakeAsync(kit);

        var other = await kit.App.AddPersonAsync("Test Other", "member");
        Assert.Equal("not_found", (await kit.AsAsync(other.Token, kit.Service<TranslateWithClaude>(), chapter)).Error!.Code);
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<TranslateWithClaude>(), chapter)).Ok);
        // the program that holds the task is told to drop it
        Assert.Equal(HttpStatusCode.Gone, (await kit.DoorAsync(HttpMethod.Post, $"/tasks/{held.GetProperty("id").GetGuid()}/alive")).StatusCode);
        Assert.Equal(0L, await TasksAsync(kit));
        await kit.RunJobsAsync();
        await kit.WorkAsync();

        var view = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Done, "Von Claude", "Claudes Brücke", Words.ByClaude, false), (view.State, view.Title, view.StoryTitle, view.TranslateBy, view.CanUseClaude));
        Assert.Contains(ChapterAi.TranslatePurpose, ai.Purposes);
    }

    [Fact]
    public async Task A_chapter_the_PC_translated_is_made_anew_from_the_original_by_Claude()
    {
        var ai = new StandInAi();
        (ai.German[1], ai.German[3], ai.German[4], ai.German[6]) = ("Brücke", "Morgen, von Claude.", "„Komm.“", "„Warte!“");
        (ai.German[0], ai.German[-1]) = ("Von Claude", "Claudes Brücke");
        await using var kit = await StartAsync(ai);
        var chapter = await PasteAsync(kit);
        await kit.RunJobsAsync();
        await kit.WorkAsync(most: 1);
        // while the speakers are looked for a job works on it
        Assert.Equal(Words.Splitting, (await kit.ReadAsync(chapter)).State);
        Assert.False((await kit.ReadAsync(chapter)).CanUseClaude);
        Assert.Equal("chapter.busy", (await kit.AsAsync(kit.Owner.Token, kit.Service<TranslateWithClaude>(), chapter)).Error!.Code);
        await kit.RunJobsAsync();
        await kit.WorkAsync();
        Assert.Equal(Words.Done, (await kit.ReadAsync(chapter)).State);

        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<TranslateWithClaude>(), chapter)).Ok);
        var started = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Translating, 0, null, 4), (started.State, started.Pieces, started.PlaySeconds, started.ToTranslate));
        await kit.RunJobsAsync();
        await kit.WorkAsync();
        Assert.Contains("Morgen, von Claude.", (await kit.PiecesAsync(chapter)).Select(p => p.Text));
        Assert.Equal(Japanese.TrimEnd(), (await kit.SqlAsync<string>("select source from chapters where id = $1", chapter))!.TrimEnd());
    }

    [Fact]
    public async Task Translating_comes_before_speaking_but_a_chapter_in_front_stays_first()
    {
        await using var kit = await StartAsync();
        var spoken = await kit.CreateAsync();
        await kit.RunJobsAsync();
        var foreign = await PasteAsync(kit);
        await kit.RunJobsAsync();
        var first = await TakeAsync(kit);
        Assert.Equal("translate", first.GetProperty("kind").GetString());
        await kit.SqlAsync("update worker_tasks set lease = null, state = 'waiting' where kind = 'translate'");
        await kit.SqlAsync("update chapters set front = 1 where id = $1", spoken);
        Assert.Equal("clip", (await TakeAsync(kit)).GetProperty("kind").GetString());
        Assert.NotEqual(Guid.Empty, foreign);
    }

    [Fact]
    public async Task The_program_sees_the_lines_of_a_translation()
    {
        await using var kit = await StartAsync();
        await PasteAsync(kit);
        await kit.RunJobsAsync();
        async Task<JsonElement> Now() => await (await kit.DoorAsync(HttpMethod.Get, "/now")).Content.ReadFromJsonAsync<JsonElement>();
        var next = (await Now()).GetProperty("next")[0];
        Assert.Equal(("translating", 0, 4), (next.GetProperty("step").GetString(), next.GetProperty("done").GetInt32(), next.GetProperty("total").GetInt32()));
        await TakeAsync(kit);
        var current = (await Now()).GetProperty("current");
        Assert.Equal(("translating", 0, 4, true), (current.GetProperty("step").GetString(), current.GetProperty("done").GetInt32(), current.GetProperty("total").GetInt32(), current.GetProperty("translation").GetBoolean()));
    }
}
