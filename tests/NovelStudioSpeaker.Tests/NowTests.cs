namespace NovelStudio.Speaker.Tests;

public class NowTests
{
    [Fact]
    public async Task What_is_spoken_is_read_and_an_older_app_says_nothing()
    {
        var answer = Answer.Json("""{"current":{"novel":"A novel","chapter":12,"done":48,"total":212},"next":[{"novel":"A novel","chapter":"Kapitel 13","total":188}]}""");
        using var server = new FakeServer(_ => answer);
        using var client = new AppClient(server.Url);
        var now = (await client.NowAsync("cak_x", CancellationToken.None))!;
        Assert.Equal(new NowChapter("A novel", "12", 48, 212), now.Current);
        Assert.Equal(new NowChapter("A novel", "Kapitel 13", 0, 188), Assert.Single(now.Next));
        answer = Answer.Json("""{"current":null,"next":[]}""");
        Assert.Null((await client.NowAsync("cak_x", CancellationToken.None))!.Current);
        answer = new Answer(404);
        Assert.Null(await client.NowAsync("cak_x", CancellationToken.None));
        answer = Answer.Json("""{"current":{"done":"x"}}""");
        Assert.Null(await client.NowAsync("cak_x", CancellationToken.None));
    }

    [Fact]
    public async Task The_new_fields_are_read_and_another_persons_chapter_has_no_name()
    {
        using var server = new FakeServer(_ => Answer.Json("""
            {"current":{"novel":"A","chapter":"Kapitel 1","done":2,"total":9,"id":"00000000-0000-0000-0000-000000000001","own":true,"step":"speaking","voices":{"done":3,"total":4},"figure":null,"text":"Hi","number":3,"left":125},
             "next":[{"novel":"","chapter":"","total":5,"id":null,"own":false,"done":0}]}
            """));
        using var client = new AppClient(server.Url);
        var now = (await client.NowAsync("cak_x", CancellationToken.None))!;
        var current = now.Current!;
        Assert.Equal((Guid.Parse("00000000-0000-0000-0000-000000000001"), true, "speaking", 3, 4, (string?)null, "Hi", (int?)3, (long?)125),
            (current.Id!.Value, current.Own, current.Step, current.VoicesDone, current.VoicesTotal, current.Figure, current.Text, current.Number, current.Left));
        var next = Assert.Single(now.Next);
        Assert.Equal((false, (Guid?)null, 5), (next.Own, next.Id, next.Total));
    }

    [Fact]
    public async Task Speak_now_asks_the_app_with_the_key_and_an_older_app_says_no()
    {
        var status = 204;
        using var server = new FakeServer(_ => new Answer(status));
        using var client = new AppClient(server.Url);
        var chapter = Guid.NewGuid();
        Assert.True(await client.FirstAsync("cak_x", chapter, CancellationToken.None));
        var asked = Assert.Single(server.Asked);
        Assert.Equal(("POST", "/api/worker/v1/first", "Bearer cak_x"), (asked.Method, asked.Path, asked.Authorization));
        Assert.Contains(chapter.ToString(), asked.Body);
        status = 404;
        Assert.False(await client.FirstAsync("cak_x", chapter, CancellationToken.None));
    }
}
