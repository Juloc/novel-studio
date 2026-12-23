using NovelStudio.Studio;

namespace NovelStudio.Tests;

/// <summary>A chapter in another language than its story's is translated first, with a real database and the stand-in AI. Invented text only.</summary>
public sealed class TranslateFlowTests
{
    private const string Japanese = "灰色の橋\n\n朝は灰色だった。\n「来て」とミラは言った。「今すぐ」\n***\nカエルは叫んだ。「待って！」\n";

    private static StandInAi Translator()
    {
        var ai = new StandInAi();
        (ai.German[-1], ai.German[0], ai.German[1]) = ("Die Brücke", "Die graue Brücke", "Die graue Brücke");
        ai.German[3] = "Der Morgen war grau.";
        ai.German[4] = "„Komm“, sagte Mira. „Jetzt sofort.“";
        ai.German[6] = "Kael rief: „Warte!“";
        return ai;
    }

    private static async Task<Guid> PasteAsync(StudioKit kit, string text = Japanese) =>
        (await kit.AsAsync(kit.Owner.Token, kit.Service<CreateChapter>(), new NewChapter("", text))).Value;

    [Fact]
    public async Task A_Japanese_text_becomes_German_pieces_with_speakers_and_keeps_the_original()
    {
        var ai = Translator();
        await using var kit = await StudioKit.StartAsync(ai, claude: true);
        var chapter = await PasteAsync(kit);
        var queued = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Translating, 4, 0), (queued.State, queued.ToTranslate, queued.Translated));
        await kit.RunJobsAsync();
        await kit.WorkAsync();

        var view = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Done, "Die graue Brücke", "Die Brücke", false), (view.State, view.Title, view.StoryTitle, view.Foreign));
        Assert.Equal(ChapterAi.TranslatePurpose, ai.Purposes[0]);
        var pieces = await kit.PiecesAsync(chapter);
        Assert.Equal(["Die graue Brücke", "Der Morgen war grau.", "Komm", "sagte Mira.", "Jetzt sofort.", "Kael rief:", "Warte!"], pieces.Select(p => p.Text));
        Assert.Contains("Mira", pieces.Select(p => p.Speaker));
        Assert.Equal(Japanese.TrimEnd(), (await kit.SqlAsync<string>("select source from chapters where id = $1", chapter))!.TrimEnd());
        Assert.Equal("Die graue Brücke\n\nDer Morgen war grau.\n„Komm“, sagte Mira. „Jetzt sofort.“\n***\nKael rief: „Warte!“",
            (await kit.SqlAsync<string>("select body from chapters where id = $1", chapter))!.TrimEnd());
    }

    [Fact]
    public async Task A_German_text_takes_no_detour()
    {
        var ai = Translator();
        await using var kit = await StudioKit.StartAsync(ai, claude: true);
        var chapter = await PasteAsync(kit, StudioKit.Text);
        Assert.Equal((Words.Splitting, 0), ((await kit.ReadAsync(chapter)).State, (await kit.ReadAsync(chapter)).ToTranslate));
        await kit.RunJobsAsync();
        Assert.DoesNotContain(ChapterAi.TranslatePurpose, ai.Purposes);
    }

    [Fact]
    public async Task A_line_that_stays_missing_fails_the_chapter_and_the_next_try_asks_only_for_it()
    {
        var ai = Translator();
        ai.German.Remove(4);
        await using var kit = await StudioKit.StartAsync(ai, claude: true);
        var chapter = await PasteAsync(kit);
        await kit.RunJobsAsync();
        var failed = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Failed, TranslateJob.Failure, 0, 3), (failed.State, failed.Error, failed.Pieces, failed.Translated));
        Assert.Equal(2, ai.Translations.Count);          // once, and the missing line once more
        Assert.DoesNotContain("[3]", ai.Translations[1]);

        ai.German[4] = "„Komm“, sagte Mira.";
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<RetryChapter>(), chapter)).Ok);
        await kit.RunJobsAsync();
        Assert.DoesNotContain("[3]", ai.Translations[2]);
        Assert.Contains("[4]", ai.Translations[2]);
        Assert.Equal(Words.Voices, (await kit.ReadAsync(chapter)).State);
    }

    [Fact]
    public async Task With_the_AI_off_a_foreign_text_is_not_spoken()
    {
        await using var kit = await StudioKit.StartAsync(claude: true);          // the real one: a new person has the AI off
        var chapter = await PasteAsync(kit);
        await kit.RunJobsAsync();
        var view = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Failed, TranslateJob.Failure, 0), (view.State, view.Error, view.Pieces));
        Assert.Equal(0L, await kit.SqlAsync<long>("select count(*) from worker_tasks"));
    }

    [Fact]
    public async Task An_older_chapter_split_from_a_foreign_text_can_be_translated_by_its_owner_only()
    {
        var ai = Translator();
        await using var kit = await StudioKit.StartAsync(ai, claude: true);
        var chapter = await kit.CreateAsync();          // a title the person typed
        await kit.RunJobsAsync();
        await kit.WorkAsync();
        var story = (await kit.ReadAsync(chapter)).Story;
        // as it was before there was a translation: the text of the chapter is foreign and nothing is kept
        await kit.SqlAsync("update chapters set body = $2 where id = $1", chapter, Japanese);
        Assert.True((await kit.ReadAsync(chapter)).Foreign);

        var other = await kit.App.AddPersonAsync("Test Other", "member");
        Assert.Equal("not_found", (await kit.AsAsync(other.Token, kit.Service<TranslateChapter>(), chapter)).Error!.Code);

        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<TranslateChapter>(), chapter)).Ok);
        var started = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Translating, 0, null), (started.State, started.Pieces, started.PlaySeconds));
        // only the narrator is left: no other chapter of the story used the figures
        Assert.Equal(1L, await kit.SqlAsync<long>("select count(*) from figures where story_id = $1", story));
        await kit.RunJobsAsync();
        await kit.WorkAsync();

        var view = await kit.ReadAsync(chapter);
        Assert.Equal((Words.Done, "Kapitel 1", "Die Brücke", false), (view.State, view.Title, view.StoryTitle, view.Foreign));
        Assert.Contains("Der Morgen war grau.", (await kit.PiecesAsync(chapter)).Select(p => p.Text));
        // done once: nothing happens again
        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<TranslateChapter>(), chapter)).Ok);
        Assert.Equal(Words.Done, (await kit.ReadAsync(chapter)).State);
    }

    [Fact]
    public async Task Figures_another_chapter_uses_stay()
    {
        var ai = Translator();
        await using var kit = await StudioKit.StartAsync(ai, claude: true);
        var first = await kit.CreateAsync();
        await kit.RunJobsAsync();
        var story = (await kit.ReadAsync(first)).Story;
        var second = (await kit.AsAsync(kit.Owner.Token, kit.Service<CreateChapter>(), new NewChapter("Zwei", StudioKit.Text, Story: story))).Value;
        await kit.RunJobsAsync();
        var figures = await kit.SqlAsync<long>("select count(*) from figures where story_id = $1", story);
        await kit.SqlAsync("update chapters set body = $2 where id = $1", second, Japanese);

        Assert.True((await kit.AsAsync(kit.Owner.Token, kit.Service<TranslateChapter>(), second)).Ok);
        Assert.Equal(figures, await kit.SqlAsync<long>("select count(*) from figures where story_id = $1", story));
    }
}
