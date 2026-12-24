using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Base.Service;
using Base.Web;
using NovelStudio.Studio;

namespace NovelStudio.Tests;

/// <summary>The pages of the studio as a browser uses them: forms with their token and origin, what belongs to whom, and the budgets of the pages with an id.</summary>
public sealed partial class StudioPagesTests
{
    [GeneratedRegex("name=\"" + RequestChecks.TokenField + "\" value=\"([^\"]+)\"")]
    private static partial Regex Token();

    private static async Task<HttpResponseMessage> GetAsync(StudioKit kit, string url, string session) => await kit.App.Client.SendAsync(kit.App.Get(url, session), TestContext.Current.CancellationToken);

    private static async Task<string> HtmlAsync(StudioKit kit, string url, string session)
    {
        var response = await GetAsync(kit, url, session);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url} answered {(int)response.StatusCode}");
        return await response.Content.ReadAsStringAsync();
    }

    /// <summary>A form sent from the app's own page: the token of <paramref name="from"/> and the origin, as the browser sends them.</summary>
    private static async Task<HttpResponseMessage> PostAsync(StudioKit kit, string from, string url, string session, params (string, string)[] fields)
    {
        var token = Token().Match(await HtmlAsync(kit, from, session));
        Assert.True(token.Success, from + " holds no form token");
        var request = kit.App.Get(url, session);
        request.Method = HttpMethod.Post;
        request.Headers.Add("Origin", "http://localhost");
        request.Content = new FormUrlEncodedContent(fields.Append((RequestChecks.TokenField, token.Groups[1].Value)).Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2)));
        return await kit.App.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static Guid Made(HttpResponseMessage response)
    {
        Assert.True((int)response.StatusCode is 302 or 303, $"the form answered {(int)response.StatusCode}");
        return Guid.Parse(response.Headers.Location!.OriginalString.Split('?')[0].Split('/')[^1]);
    }

    [Fact]
    public async Task A_chapter_sent_through_the_form_gets_its_titles_by_itself_and_becomes_an_audio_play()
    {
        await using var kit = await StudioKit.StartAsync(new StandInAi());
        var who = kit.Owner.Token;
        var chapter = Made(await PostAsync(kit, "/chapters/new", "/chapters/new", who, ("story", "new"), ("storyTitle", ""), ("language", "de"), ("title", ""), ("text", "Die Brücke\r\n\r\n" + StudioKit.Text)));
        await kit.RunJobsAsync();
        var running = await HtmlAsync(kit, "/chapters/" + chapter, who);
        Assert.Contains("data-job=\"running\"", running);
        var part = await HtmlAsync(kit, "/parts/chapters/" + chapter, who);
        Assert.Contains("data-job", part);
        // the bar of the list and the bar of the chapter's own page say the same
        static string Share(string html) => System.Text.RegularExpressions.Regex.Match(html, "aria-valuenow=\"([0-9.]+)\"").Groups[1].Value;
        Assert.NotEqual("", Share(part));
        Assert.Equal(Share(part), Share(await HtmlAsync(kit, "/parts/chapters", who)));
        await kit.WorkAsync();

        var view = await kit.ReadAsync(chapter);
        Assert.Equal(("Die Brücke", "Die Brücke", Words.Done), (view.Title, view.StoryTitle, view.State));
        var done = await HtmlAsync(kit, "/chapters/" + chapter, who);
        Assert.Contains("/studio/chapters/" + chapter + "/play?download=1", done);
        Assert.Contains("Mira", done);
        var download = await GetAsync(kit, "/studio/chapters/" + chapter + "/play?download=1", who);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Contains("Die Brücke", await HtmlAsync(kit, "/", who));

        // the bell rang once, with a link to the chapter
        Assert.Equal(1L, await kit.SqlAsync<long>("select count(*) from notifications where link = $1", "/chapters/" + chapter));

        // without a title and without a heading: "Kapitel 2" of the same story
        var second = Made(await PostAsync(kit, "/chapters/new", "/chapters/new", who, ("story", view.Story.ToString()), ("title", ""), ("text", "„Halt!“, rief Mira.")));
        Assert.Equal("Kapitel 2", (await kit.ReadAsync(second)).Title);
    }

    [Fact]
    public async Task The_page_says_who_translates_and_offers_Claude_and_the_setting_is_saved()
    {
        await using var kit = await StudioKit.StartAsync(new StandInAi());
        var who = kit.Owner.Token;
        var made = await kit.AsAsync(who, kit.Service<CreateChapter>(), new NewChapter("", "朝は灰色だった。\n「来て」とミラは言った。\n"));
        var here = "/chapters/" + made.Value;
        await kit.RunJobsAsync();
        var waiting = await HtmlAsync(kit, here, who);
        Assert.Contains("Mit Claude übersetzen", waiting);
        Assert.Contains("Wartet auf den PC", waiting);
        await kit.WorkAsync(most: 1);
        await kit.RunJobsAsync();
        await kit.WorkAsync();
        var done = await HtmlAsync(kit, here, who);
        Assert.Contains("Übersetzt von deinem PC", done);
        Assert.Contains("Mit Claude übersetzen", done);

        Assert.Contains("Übersetzen mit", await HtmlAsync(kit, "/settings/translation", who));
        // a settings area, not a place to work in: the list of the settings leads there
        Assert.Contains("href=\"/settings/translation\"", await HtmlAsync(kit, "/settings", who));
        var saved = await PostAsync(kit, "/settings/translation", "/settings/translation", who, ("translate_with", "claude"));
        Assert.True((int)saved.StatusCode is 302 or 303);
        Assert.Equal("\"claude\"", await kit.SqlAsync<string>("select value::text from user_settings where user_id = $1 and key = 'translate_with'", kit.Owner.Id));

        Assert.True((int)(await PostAsync(kit, here, here, who, ("do", "claude"))).StatusCode is 302 or 303);
        Assert.Equal(Words.ByClaude, (await kit.ReadAsync(made.Value)).TranslateBy);
    }

    [Fact]
    public async Task A_text_file_is_put_into_the_field_and_a_file_that_is_no_text_is_refused()
    {
        await using var kit = await StudioKit.StartAsync();
        var who = kit.Owner.Token;
        var good = await UploadAsync(kit, who, "\uFEFFDer Morgen war grau."u8.ToArray());
        Assert.Contains("Der Morgen war grau.", good);
        var bad = await UploadAsync(kit, who, [0x80, 0xFE, 0xFF, 0x00]);
        Assert.Contains("Das ist keine lesbare Textdatei", bad);
    }

    private static async Task<string> UploadAsync(StudioKit kit, string who, byte[] bytes)
    {
        var token = Token().Match(await HtmlAsync(kit, "/chapters/new", who)).Groups[1].Value;
        var request = kit.App.Get("/chapters/new", who);
        request.Method = HttpMethod.Post;
        request.Headers.Add("Origin", "http://localhost");
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        request.Content = new MultipartFormDataContent { { new StringContent(token), RequestChecks.TokenField }, { file, "file", "chapter.txt" } };
        var response = await kit.App.Client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Without_the_AI_everything_can_be_done_by_hand()
    {
        await using var kit = await StudioKit.StartAsync();          // a new person has the AI off
        var who = kit.Owner.Token;
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();
        await kit.WorkAsync();
        var view = await kit.ReadAsync(chapter);
        Assert.Contains("Die KI war aus. Darum liest", WebUtility.HtmlDecode(await HtmlAsync(kit, "/chapters/" + chapter, who)));

        var voices = "/stories/" + view.Story + "/voices";
        var add = await PostAsync(kit, "/stories/" + view.Story + "/figures/new", "/stories/" + view.Story + "/figures/new", who, ("name", "Mira"), ("sex", "female"), ("age", "teen"));
        Assert.True((int)add.StatusCode is 302 or 303);
        var mira = (await kit.AsAsync(who, kit.Service<ReadFigures>(), view.Story)).Value.Single(f => f.Name == "Mira");
        var piece = (await kit.PiecesAsync(chapter))[1];
        var here = "/chapters/" + chapter + "/pieces/" + piece.Id;
        var saved = await PostAsync(kit, here, here, who, ("figure", mira.Number.ToString()), ("mood", "glad"), ("text", piece.Text));
        Assert.True((int)saved.StatusCode is 302 or 303);
        Assert.Equal(["clip", "speak", "mix"], (await kit.WorkAsync()).Distinct());

        var page = "/stories/" + view.Story + "/figures/" + mira.Id;
        Assert.True((int)(await PostAsync(kit, page, page, who, ("do", "choose"), ("seed", (await kit.AsAsync(who, kit.Service<ReadFigures>(), view.Story)).Value.Single(f => f.Name == "Mira").Seeds[1].Seed.ToString()))).StatusCode is 302 or 303);
        await kit.WorkAsync();
        Assert.True((int)(await PostAsync(kit, page, page, who, ("do", "figure"), ("name", "Mirabel"), ("sex", "female"), ("age", "old"))).StatusCode is 302 or 303);
        await kit.WorkAsync();
        var changed = (await kit.AsAsync(who, kit.Service<ReadFigures>(), view.Story)).Value.Single(f => f.Name == "Mirabel");
        Assert.Equal(("old", "Mira"), (changed.Age, changed.Aliases.Single()));
        Assert.Equal(Words.Done, (await kit.ReadAsync(chapter)).State);
        Assert.Contains("Mirabel", await HtmlAsync(kit, voices, who));
        // a figure speaks now: the notice no longer says that the narrator reads everything
        var after = WebUtility.HtmlDecode(await HtmlAsync(kit, "/chapters/" + chapter, who));
        Assert.Contains("nur dort erkannt", after);
        Assert.DoesNotContain("Darum liest der Erzähler alles.", after);
    }

    [Fact]
    public async Task Another_person_neither_sees_nor_changes_a_chapter_and_the_pages_keep_their_budgets()
    {
        await using var kit = await StudioKit.StartAsync(new StandInAi());
        var other = await kit.App.AddPersonAsync("Test Other", "member");
        var chapter = await kit.CreateAsync();
        await kit.RunJobsAsync();
        await kit.WorkAsync();
        var view = await kit.ReadAsync(chapter);
        var piece = (await kit.PiecesAsync(chapter))[1];
        var mira = (await kit.AsAsync(kit.Owner.Token, kit.Service<ReadFigures>(), view.Story)).Value.Single(f => f.Name == "Mira");
        var (c, s) = ("/chapters/" + chapter, "/stories/" + view.Story);
        string[] pages = [c, c + "/edit", c + "/edit?filter=unsure", c + "/pieces/" + piece.Id, c + "/delete", s + "/voices", s + "/figures/new", s + "/figures/" + mira.Id];

        foreach (var url in pages)
        {
            var mine = await GetAsync(kit, url, kit.Owner.Token);
            Assert.True(mine.StatusCode == HttpStatusCode.OK, $"{url} answered {(int)mine.StatusCode}");
            var counts = Regex.Match(mine.Headers.GetValues("X-Base-Counts").Single(), @"calls=(\d+), trips=(\d+), statements=\d+, bytes=(\d+)");
            Assert.True(int.Parse(counts.Groups[1].Value) <= 3 && int.Parse(counts.Groups[2].Value) <= 3 && int.Parse(counts.Groups[3].Value) <= 100_000, $"{url}: {counts.Value}");
            Assert.True((await GetAsync(kit, url, other.Token)).StatusCode == HttpStatusCode.NotFound, url + " opens for another person");
        }
        foreach (var url in new[] { "/parts/chapters/" + chapter, "/studio/chapters/" + chapter + "/play", "/studio/pieces/" + piece.Id + "/sound", "/studio/figures/" + mira.Id + "/clips/" + mira.Seeds[0].Seed })
            Assert.True((await GetAsync(kit, url, other.Token)).StatusCode == HttpStatusCode.NotFound, url + " opens for another person");
        Assert.DoesNotContain(view.Title, await HtmlAsync(kit, "/", other.Token));

        // the other person's own token, from a page they may open, sent to the owner's addresses
        (string Url, (string, string)[] Fields)[] changes =
        [
            (c, [("do", "retry")]), (c, [("do", "ai")]), (c + "/delete", []), (c + "/pieces/" + piece.Id, [("figure", "0"), ("mood", "sad"), ("text", "Nein.")]),
            (s + "/figures/new", [("name", "Fremd"), ("sex", "male"), ("age", "old")]), (s + "/figures/" + mira.Id, [("do", "figure"), ("name", "Fremd"), ("sex", "male"), ("age", "old")]),
        ];
        foreach (var (url, fields) in changes)
        {
            var response = await PostAsync(kit, "/chapters/new", url, other.Token, fields);
            Assert.True((int)response.StatusCode is 403 or 404, $"{url} answered another person with {(int)response.StatusCode}");
        }
        Assert.Equal((Words.Done, 7), ((await kit.ReadAsync(chapter)).State, (await kit.PiecesAsync(chapter)).Count));
        Assert.Equal("glad", (await kit.PiecesAsync(chapter))[1].Mood);
        Assert.Equal(["Mira"], (await kit.AsAsync(kit.Owner.Token, kit.Service<ReadFigures>(), view.Story)).Value.Where(f => f.Number == mira.Number).Select(f => f.Name));
        var missing = await PostAsync(kit, "/chapters/new", "/chapters/new", other.Token, ("story", view.Story.ToString()), ("text", "Hallo."));
        Assert.True((int)missing.StatusCode is 404 or 200, "a chapter in another person's story");
        Assert.Equal(1L, await kit.SqlAsync<long>("select count(*) from chapters"));

        // the owner removes it, and with the last chapter nothing of it is left to open
        Assert.True((int)(await PostAsync(kit, c + "/delete", c + "/delete", kit.Owner.Token)).StatusCode is 302 or 303);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, c, kit.Owner.Token)).StatusCode);
    }

    [Fact]
    public async Task The_speaking_program_is_offered_then_listed_with_what_it_says()
    {
        var file = Path.GetTempFileName();
        try
        {
            await using var kit = await StudioKit.StartAsync(program: new SpeakerProgram(file));
            var who = kit.Admin.Token;
            await kit.SqlAsync("delete from connected_apps");
            var page = await HtmlAsync(kit, "/settings/worker", who);
            Assert.Contains("href=\"/settings/worker/program\"", page);
            Assert.DoesNotContain("/revoke", page);

            var (id, key) = await kit.ConnectAsync(47802);
            async Task<string> Says(object state)
            {
                Assert.Equal(HttpStatusCode.NoContent, (await kit.DoorAsync(HttpMethod.Post, "/state", JsonContent.Create(state), key)).StatusCode);
                return await HtmlAsync(kit, "/settings/worker", who);
            }
            // a program of an older version names one step and its amount
            page = await Says(new { name = "<b>worker.ready</b>", version = "1", phase = "setup", step = "models", done = 42, total = 100 });
            Assert.Contains("&lt;b&gt;worker.ready&lt;/b&gt;", page);
            Assert.Contains("42", page);
            Assert.Contains($"/settings/connected-apps/{id}/revoke", page);
            Assert.Contains("NVIDIA", await Says(new { name = "PC", version = "1", phase = "problem", code = "no_card" }));
            await kit.SqlAsync("update speaking_programs set seen_at = now() - interval '1 hour'");
            Assert.DoesNotContain("NVIDIA", await HtmlAsync(kit, "/settings/worker", who));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task The_page_shows_each_phase_of_a_connected_program()
    {
        var file = Path.GetTempFileName();
        try
        {
            await using var kit = await StudioKit.StartAsync(ai: new StandInAi(), program: new SpeakerProgram(file));
            var who = kit.Admin.Token;
            await kit.SqlAsync("delete from connected_apps");
            var (id, key) = await kit.ConnectAsync(47802);
            async Task<string> Says(object state)
            {
                Assert.Equal(HttpStatusCode.NoContent, (await kit.DoorAsync(HttpMethod.Post, "/state", JsonContent.Create(state), key)).StatusCode);
                return WebUtility.HtmlDecode(await HtmlAsync(kit, "/settings/worker", who));
            }
            object Phase(string phase) => new { name = "PC", version = "1", phase };

            // connected, nothing said yet
            var page = WebUtility.HtmlDecode(await HtmlAsync(kit, "/settings/worker", who));
            Assert.Contains("Wähle dort den Ordner", page);
            Assert.Contains("PC trennen", page);
            Assert.DoesNotContain("Novel Studio (PC)", page);        // the PC, not what the program calls itself

            var parts = new { libraries = new { done = 3_100_000_000, total = 3_100_000_000 }, install = new { done = 12, total = 47 }, models = new { done = 1_200_000_000, total = 10_700_000_000 } };
            page = await Says(new { name = "PC", version = "1", phase = "setup", parts, percent = 42, speed = 64_000_000, left = 450 });
            foreach (var text in new[] { "42", "64", "MB/s", "8", "Min.", "Programmteile laden", "Programmteile einbauen", "Stimmen laden", "12 von 47", "1,2", "11", "fertig", "läuft" })
                Assert.Contains(text, page);
            Assert.DoesNotContain("/chapters/new", page);

            // paused by the person: how far it is stays, nothing runs
            page = await Says(new { name = "PC", version = "1", phase = "paused", parts, percent = 42 });
            Assert.Contains("Pausiert", page);
            Assert.Contains("12 von 47", page);
            Assert.DoesNotContain("läuft", page);

            page = await Says(Phase("ready"));
            Assert.Contains("Erstes Kapitel einfügen", page);
            Assert.Contains("href=\"/chapters/new\"", page);
            Assert.DoesNotContain("Programmteile", page);
            var own = (await kit.AsAsync(who, kit.Service<CreateChapter>(), new NewChapter("Das eigene Kapitel", StudioKit.Text, StoryTitle: "Eigene Geschichte"))).Value;
            Assert.Contains("Neues Kapitel einfügen", await Says(Phase("ready")));

            // another person's chapter is spoken: how far it is, but not its name
            await kit.CreateAsync();
            await kit.RunJobsAsync();
            await kit.SqlAsync("delete from worker_tasks where chapter_id = $1", own);
            Assert.Equal(HttpStatusCode.OK, (await kit.TakeAsync(key)).StatusCode);
            page = await Says(Phase("working"));
            Assert.Contains("Ein Kapitel", page);
            Assert.Matches("Satz 0 von [1-9]", page);
            Assert.DoesNotContain("Die Brücke", page);
            // the same chapter, when it is the person's own
            await kit.SqlAsync("update stories set user_id = $1", kit.Admin.Id);
            page = WebUtility.HtmlDecode(await HtmlAsync(kit, "/settings/worker", who));
            Assert.Contains("Die Brücke", page);
            Assert.Contains("Kapitel 1</a>", page);

            Assert.Contains("Wartet", await Says(Phase("waiting")));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task The_way_back_from_the_program_does_not_end_at_the_sign_in()
    {
        await using var kit = await StudioKit.StartAsync();
        // the browser came from the program's own address: it holds back the strict cookie
        HttpRequestMessage Visit(string url)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("Sec-Fetch-Site", "cross-site");
            return request;
        }
        var first = await kit.App.Client.SendAsync(Visit("/settings/worker"));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Contains("/settings/worker?", await first.Content.ReadAsStringAsync());
        // a second time without a cookie there really is no session
        var second = await kit.App.Client.SendAsync(Visit("/settings/worker?" + Base.Ui.PageAttribute.BounceMark + "=1"));
        Assert.Equal(HttpStatusCode.SeeOther, second.StatusCode);
        Assert.StartsWith("/sign-in", second.Headers.Location!.ToString());
    }

    [Fact]
    public async Task A_build_without_the_program_says_so_on_the_page()
    {
        await using var kit = await StudioKit.StartAsync(program: new SpeakerProgram(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
        await kit.SqlAsync("delete from connected_apps");
        var page = await HtmlAsync(kit, "/settings/worker", kit.Admin.Token);
        Assert.DoesNotContain("/settings/worker/program", page);
    }

    [Fact]
    public async Task The_page_of_the_speaking_program_is_the_administrators()
    {
        await using var kit = await StudioKit.StartAsync();
        var who = kit.Admin.Token;
        Assert.Equal(HttpStatusCode.NoContent, (await kit.TakeAsync()).StatusCode);
        Assert.True(Assert.Single((await kit.AsAsync(who, kit.Service<ReadSpeakers>(), default)).Value).Lately);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(kit, "/settings/worker", kit.Owner.Token)).StatusCode);

        // large AI jobs are allowed on the same page
        Assert.True((int)(await PostAsync(kit, "/settings/worker", "/settings/worker", who, ("do", "orders"), ("allow", "1"))).StatusCode is 302 or 303);
        Assert.Contains("1000", await kit.SqlAsync<string>("select value::text from instance_settings where key = 'ai.order_calls'"));
    }
}
