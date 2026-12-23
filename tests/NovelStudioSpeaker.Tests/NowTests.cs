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
}
