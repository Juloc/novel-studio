using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using NovelStudio.Studio;

namespace NovelStudio.Tests;

/// <summary>The figures of a chapter: the wait at new ones, "go on", merging and removing before and after the speakers, with a real database and the stand-in AI. Invented text only.</summary>
public sealed partial class FigureCheckTests
{
    [GeneratedRegex("name=\"" + Base.Service.RequestChecks.TokenField + "\" value=\"([^\"]+)\"")]
    private static partial Regex Token();

    [Theory]
    [InlineData("Mira kam. Miras Hut lag da, mira rief. Admira nicht.", 2, "Mira")]
    [InlineData("Oma Hedda rief. Hedda schwieg.", 2, "Hedda", "Oma Hedda")]
    [InlineData("Die alte Frau winkte; die alte Frau ging.", 2, "die alte Frau")]
    [InlineData("Niemand.", 0, "Kael")]
    public void Whole_words_are_counted_once_each(string text, int expected, params string[] names) => Assert.Equal(expected, ChapterFigureStore.Count(text, names));

    private static async Task<IReadOnlyList<FigureView>> FiguresAsync(StudioKit kit, Guid chapter) =>
        (await kit.AsAsync(kit.Owner.Token, kit.Service<ReadFigures>(), (await kit.ReadAsync(chapter)).Story)).Value;

    private static async Task<Guid> IdAsync(StudioKit kit, Guid chapter, string name) => (await FiguresAsync(kit, chapter)).Single(f => f.Name == name).Id;

    private static Task<long> BellAsync(StudioKit kit, Guid chapter) => kit.SqlAsync<long>("select count(*) from notifications where link = $1", "/chapters/" + chapter)!;

    private static async Task<Guid> AnotherAsync(StudioKit kit, Guid chapter, string text = StudioKit.Text) =>
        (await kit.AsAsync(kit.Owner.Token, kit.Service<CreateChapter>(), new NewChapter("Zwei", text, Story: (await kit.ReadAsync(chapter)).Story))).Value;

    private static async Task<string> HtmlAsync(StudioKit kit, string url, string session)
    {
        var response = await kit.App.Client.SendAsync(kit.App.Get(url, session), TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url} answered {(int)response.StatusCode}");
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> PostAsync(StudioKit kit, string url, string session, params (string, string)[] fields)
    {
        var token = Token().Match(await HtmlAsync(kit, "/chapters/new", session));
        var request = kit.App.Get(url, session);
        request.Method = HttpMethod.Post;
        request.Headers.Add("Origin", "http://localhost");
        request.Content = new FormUrlEncodedContent(fields.Append((Base.Service.RequestChecks.TokenField, token.Groups[1].Value)).Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2)));
        return await kit.App.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task New_figures_wait_for_the_person_and_go_on_after_the_confirmation()
    {
        var ai = new StandInAi();
        await using var kit = await StudioKit.StartAsync(ai, wait: true);
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();

        var waiting = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Checking, true, true), (waiting.State, waiting.Listed, waiting.Waits));
        Assert.Equal([("Mira", true, 1), ("Kael", true, 1)], waiting.Figures.Select(f => (f.Name, f.Fresh, f.Mentions)));
        Assert.Equal([ChapterAi.FiguresPurpose], ai.Purposes);
        Assert.Null(await kit.SqlAsync<Guid?>("select order_id from chapters where id = $1", chapter));          // no order stays open while a person thinks
        Assert.Empty(await kit.WorkAsync());
        Assert.Equal(1L, await BellAsync(kit, chapter));

        var page = await HtmlAsync(kit, "/chapters/" + chapter, kit.Owner.Token);
        foreach (var text in new[] { "Wartet auf dich", "Figuren in diesem Kapitel", "2 neu", "kommt 1-mal vor", "Passt, weiter", "Bei neuen Figuren auf mich warten", "Figur fehlt" })
            Assert.Contains(text, page);
        static string Share(string html) => Regex.Match(html, "aria-valuenow=\"([0-9.]+)\"").Groups[1].Value;
        var list = await HtmlAsync(kit, "/parts/chapters", kit.Owner.Token);
        Assert.Contains("Wartet auf dich", list);
        Assert.Equal(Share(await HtmlAsync(kit, "/parts/chapters/" + chapter, kit.Owner.Token)), Share(list));

        Assert.True((int)(await PostAsync(kit, "/chapters/" + chapter, kit.Owner.Token, ("do", "confirm"))).StatusCode is 302 or 303);
        Assert.Equal(Words.Labelling, (await kit.ReadAsync(chapter)).State);
        await kit.RunJobsAsync();
        await kit.WorkAsync();
        Assert.Equal((Words.Done, Words.AiDone), ((await kit.ReadAsync(chapter)).State, (await kit.ReadAsync(chapter)).Ai));
        Assert.Equal(2L, await BellAsync(kit, chapter));
        var done = await HtmlAsync(kit, "/chapters/" + chapter, kit.Owner.Token);
        Assert.Contains("Figuren in diesem Kapitel", done);
        Assert.DoesNotContain("Passt, weiter", done);

        // the next chapter of the story finds nothing new: it does not wait
        var second = await AnotherAsync(kit, chapter);
        await kit.RunJobsAsync();
        // the same text: its sounds are there already, so only the audio play is missing
        Assert.Equal(Words.Mixing, (await kit.ReadAsync(second)).State);
        Assert.Equal([false, false], (await kit.ReadAsync(second)).Figures.Select(f => f.Fresh));
    }

    [Fact]
    public async Task No_wait_with_the_switch_off_without_the_AI_or_for_a_chapter_from_before()
    {
        await using (var kit = await StudioKit.StartAsync(new StandInAi()))
        {
            var chapter = await kit.CreateAsync();
            await kit.RunJobsAsync();
            Assert.Equal((Words.Voices, false), ((await kit.ReadAsync(chapter)).State, (await kit.ReadAsync(chapter)).Waits));
            Assert.Equal(2, (await kit.ReadAsync(chapter)).Figures.Count(f => f.Fresh));
        }
        await using (var kit = await StudioKit.StartAsync(wait: true))          // the real one: a new person has the AI off
        {
            var chapter = await kit.CreateAsync();
            await kit.RunJobsAsync();
            Assert.Equal(Words.Voices, (await kit.ReadAsync(chapter)).State);
        }
        await using (var kit = await StudioKit.StartAsync(new StandInAi(), wait: true))
        {
            var chapter = await kit.CreateAsync();
            await kit.SqlAsync("update chapters set may_wait = false where id = $1", chapter);          // as the migration leaves a chapter that was here before
            await kit.RunJobsAsync();
            Assert.Equal(Words.Voices, (await kit.ReadAsync(chapter)).State);
        }
    }

    [Fact]
    public async Task Switching_the_wait_off_lets_the_waiting_chapter_go_on()
    {
        await using var kit = await StudioKit.StartAsync(new StandInAi(), wait: true);
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();
        Assert.True((int)(await PostAsync(kit, "/chapters/" + chapter, kit.Owner.Token, ("do", "wait"))).StatusCode is 302 or 303);
        var view = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Labelling, false), (view.State, view.Waits));
        await kit.RunJobsAsync();
        Assert.Equal(Words.Voices, (await kit.ReadAsync(chapter)).State);
    }

    [Fact]
    public async Task Merging_before_the_speakers_and_after_the_audio_play()
    {
        await using var kit = await StudioKit.StartAsync(new StandInAi(), wait: true);
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();
        var (mira, kael) = (await IdAsync(kit, chapter, "Mira"), await IdAsync(kit, chapter, "Kael"));
        var dialog = "/chapters/" + chapter + "/figures/" + kael;
        Assert.True((int)(await PostAsync(kit, dialog, kit.Owner.Token, ("name", "Kael"), ("sex", "male"), ("age", "old"), ("same", mira.ToString()))).StatusCode is 302 or 303);

        var one = Assert.Single((await kit.ReadAsync(chapter)).Figures);
        Assert.Equal(("Mira", 2), (one.Name, one.Mentions));
        Assert.Equal(["Kael"], (await FiguresAsync(kit, chapter)).Single(f => f.Id == mira).Aliases);
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<ConfirmFigures>(), chapter)).Ok);
        await kit.RunJobsAsync();
        await kit.WorkAsync();
        Assert.Equal(Words.Done, (await kit.ReadAsync(chapter)).State);
        Assert.All(await kit.PiecesAsync(chapter), p => Assert.True(p.Figure is 0 or 1));

        // and after: a figure added by hand says a sentence, then it is the same as Mira
        var story = (await kit.ReadAsync(chapter)).Story;
        var other = (await kit.AsAsync(kit.Owner.Token, kit.Service<AddFigure>(), new NewFigure(story, "Joris", "male", "adult", chapter))).Value;
        var number = (await FiguresAsync(kit, chapter)).Single(f => f.Id == other).Number;
        var piece = (await kit.PiecesAsync(chapter))[1];
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<SetPiece>(), new PieceChange(piece.Id, Figure: number))).Ok);
        await kit.WorkAsync();
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<MergeFigure>(), new FigureMerge(other, mira))).Ok);
        // the sentence sounds as it did before under Mira: that sound is kept, only the audio play is put together again
        Assert.Equal(["mix"], await kit.WorkAsync());
        Assert.Equal((Words.Done, 1), ((await kit.ReadAsync(chapter)).State, (await kit.PiecesAsync(chapter))[1].Figure));
        Assert.Equal("invalid", (await kit.AsAsync(kit.Owner.Token, kit.Service<MergeFigure>(), new FigureMerge(mira, mira))).Error!.Code);
    }

    [Fact]
    public async Task A_removed_figure_leaves_its_sentences_to_the_narrator_and_does_not_come_back()
    {
        await using var kit = await StudioKit.StartAsync(new StandInAi(), wait: true);
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();
        // before the speakers
        var remove = "/chapters/" + chapter + "/figures/" + await IdAsync(kit, chapter, "Mira") + "/remove";
        Assert.True((int)(await PostAsync(kit, remove, kit.Owner.Token)).StatusCode is 302 or 303);
        Assert.Equal(["Kael"], (await kit.ReadAsync(chapter)).Figures.Select(f => f.Name));
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<ConfirmFigures>(), chapter)).Ok);
        await kit.RunJobsAsync();
        await kit.WorkAsync();
        Assert.Equal(Words.Done, (await kit.ReadAsync(chapter)).State);

        // a later chapter: the AI names Mira again, and she stays gone
        var second = await AnotherAsync(kit, chapter);
        await kit.RunJobsAsync();
        Assert.DoesNotContain("Mira", (await FiguresAsync(kit, second)).Select(f => f.Name));
        await kit.WorkAsync();

        // after the audio play: what Kael says goes to the narrator, not sure, and is made again
        var kael = await IdAsync(kit, chapter, "Kael");
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<RemoveFigure>(), kael)).Ok);
        var made = await kit.WorkAsync();
        Assert.Contains("speak", made);
        var pieces = await kit.PiecesAsync(chapter);
        Assert.All(pieces, p => Assert.Equal(0, p.Figure));
        Assert.False(pieces[^1].Sure);
        Assert.Equal(Words.Done, (await kit.ReadAsync(chapter)).State);

        // added by hand the name is welcome again
        var story = (await kit.ReadAsync(chapter)).Story;
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<AddFigure>(), new NewFigure(story, "Mira", "female", "adult", chapter))).Ok);
        Assert.Equal(0L, await kit.SqlAsync<long>("select count(*) from removed_names where name = 'Mira'"));
    }

    [Fact]
    public async Task A_chapter_from_before_gets_its_card_without_waiting()
    {
        await using var kit = await StudioKit.StartAsync(new StandInAi(), wait: true);
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<ConfirmFigures>(), chapter)).Ok);
        await kit.RunJobsAsync();
        await kit.WorkAsync();
        // as the update finds it: figures and sentences are there, no list
        await kit.SqlAsync("delete from chapter_figures");
        await kit.SqlAsync("update chapters set figures_listed = false, may_wait = false where id = $1", chapter);
        Assert.False((await kit.ReadAsync(chapter)).Listed);

        await ActivatorUtilities.CreateInstance<StudioSweep>(kit.App.App.Services).ListOldAsync(TestContext.Current.CancellationToken);

        var view = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Done, true), (view.State, view.Listed));
        Assert.Equal([("Mira", false, 1), ("Kael", false, 1)], view.Figures.Select(f => (f.Name, f.Fresh, f.Mentions)));

        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<AddFigure>(), new NewFigure(view.Story, "Joris", "male", "adult", chapter))).Ok);
        Assert.Contains("von dir angelegt", await HtmlAsync(kit, "/chapters/" + chapter, kit.Owner.Token));
    }

    [Fact]
    public async Task Nothing_is_merged_or_removed_while_a_job_reads_the_figures()
    {
        await using var kit = await StudioKit.StartAsync(new StandInAi());
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();
        await kit.SqlAsync("update chapters set state = 'labelling', labelled = false where id = $1", chapter);
        var (mira, kael) = (await IdAsync(kit, chapter, "Mira"), await IdAsync(kit, chapter, "Kael"));
        Assert.Equal("chapter.busy", (await kit.AsAsync(kit.Owner.Token, kit.Service<RemoveFigure>(), mira)).Error!.Code);
        Assert.Equal("chapter.busy", (await kit.AsAsync(kit.Owner.Token, kit.Service<MergeFigure>(), new FigureMerge(kael, mira))).Error!.Code);
    }

    [Fact]
    public async Task A_second_person_does_none_of_it_and_the_pages_keep_their_budgets()
    {
        await using var kit = await StudioKit.StartAsync(new StandInAi(), wait: true);
        var other = await kit.App.AddPersonAsync("Test Other", "member");
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();
        var (mira, kael) = (await IdAsync(kit, chapter, "Mira"), await IdAsync(kit, chapter, "Kael"));
        var story = (await kit.ReadAsync(chapter)).Story;
        var c = "/chapters/" + chapter;
        string[] pages = [c, c + "/figures/new", c + "/figures/" + mira, c + "/figures/" + mira + "/remove"];
        foreach (var url in pages)
        {
            var mine = await kit.App.Client.SendAsync(kit.App.Get(url, kit.Owner.Token), TestContext.Current.CancellationToken);
            Assert.True(mine.StatusCode == HttpStatusCode.OK, $"{url} answered {(int)mine.StatusCode}");
            var counts = Regex.Match(mine.Headers.GetValues("X-Base-Counts").Single(), @"calls=(\d+), trips=(\d+), statements=\d+, bytes=(\d+)");
            Assert.True(int.Parse(counts.Groups[1].Value) <= 3 && int.Parse(counts.Groups[2].Value) <= 3 && int.Parse(counts.Groups[3].Value) <= 100_000, $"{url}: {counts.Value}");
            var theirs = await kit.App.Client.SendAsync(kit.App.Get(url, other.Token), TestContext.Current.CancellationToken);
            Assert.True(theirs.StatusCode == HttpStatusCode.NotFound, url + " opens for another person");
        }

        Assert.Equal("not_found", (await kit.AsAsync(other.Token, kit.Service<ConfirmFigures>(), chapter)).Error!.Code);
        Assert.Equal("not_found", (await kit.AsAsync(other.Token, kit.Service<MergeFigure>(), new FigureMerge(kael, mira))).Error!.Code);
        Assert.Equal("not_found", (await kit.AsAsync(other.Token, kit.Service<RemoveFigure>(), mira)).Error!.Code);
        Assert.Equal("not_found", (await kit.AsAsync(other.Token, kit.Service<AddFigure>(), new NewFigure(story, "Fremd", "male", "old", chapter))).Error!.Code);
        foreach (var (url, fields) in new (string, (string, string)[])[] { (c, [("do", "confirm")]), (c, [("do", "wait")]), (c + "/figures/" + mira + "/remove", []) })
            Assert.True((int)(await PostAsync(kit, url, other.Token, fields)).StatusCode is 403 or 404, url + " takes another person's post");
        Assert.Equal((Words.Checking, 2), ((await kit.ReadAsync(chapter)).State, (await kit.ReadAsync(chapter)).Figures.Count));
    }
}
