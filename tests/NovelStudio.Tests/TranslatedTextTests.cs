using System.Net;
using System.Text.RegularExpressions;
using NovelStudio.Studio;

namespace NovelStudio.Tests;

/// <summary>The translated text on the chapter's page, before there is an audio play: with a real database and the stand-in AI. Invented text only.</summary>
public sealed partial class StudioPagesTests
{
    private const string Heading = "id=\"translated-text\"";

    private const string Foreign = "灰色の橋\n\n朝は灰色だった。\n「来て」とミラは言った。\n";

    private static async Task<Guid> ForeignAsync(StudioKit kit) =>
        (await kit.AsAsync(kit.Owner.Token, kit.Service<CreateChapter>(), new NewChapter("", Foreign))).Value;

    private static StandInAi German()
    {
        var ai = new StandInAi();
        (ai.German[-1], ai.German[0], ai.German[1]) = ("Die Bruecke", "Die graue Bruecke", "Die graue Bruecke");
        ai.German[3] = "Der Morgen war <b>grau</b> & still.";
        ai.German[4] = "Komm, sagte Mira.";
        return ai;
    }

    // a translated chapter that waits for the PC, its text replaced by a long one
    private static async Task<Guid> LongAsync(StudioKit kit)
    {
        var chapter = await ForeignAsync(kit);
        await kit.RunJobsAsync();
        var lines = Enumerable.Range(1, 900).Select(n => $"Satz {n}: der Nebel lag lange über dem stillen Wasser und niemand sprach ein Wort.");
        await kit.SqlAsync<int>("update chapters set body = $2 where id = $1 returning 1", chapter, string.Join("\n\n", lines) + "\n\nSchlusswort.");
        return chapter;
    }

    [Fact]
    public async Task The_translated_text_stands_on_the_page_after_translating_and_goes_when_the_play_is_there()
    {
        await using var kit = await StudioKit.StartAsync(German(), claude: true);
        var who = kit.Owner.Token;
        var chapter = await ForeignAsync(kit);
        var page = "/chapters/" + chapter;
        Assert.DoesNotContain(Heading, await HtmlAsync(kit, page, who));
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, "/parts/chapters/" + chapter + "/text", who)).StatusCode);

        await kit.RunJobsAsync();
        var html = await HtmlAsync(kit, page, who);
        Assert.Contains(Heading, html);
        Assert.True(html.IndexOf(Heading, StringComparison.Ordinal) < html.IndexOf("Übersetzt von Claude", StringComparison.Ordinal));
        // the text is data: written encoded, on the page and at the part
        foreach (var shown in new[] { html, await HtmlAsync(kit, "/parts/chapters/" + chapter, who), await HtmlAsync(kit, "/parts/chapters/" + chapter + "/text", who) })
        {
            Assert.Contains("&lt;b&gt;grau&lt;/b&gt;", shown);
            Assert.DoesNotContain("<b>grau", shown);
        }
        // a short text stands whole, so there is nothing to open
        Assert.DoesNotContain("/text?open=1", html);

        await kit.SqlAsync<int>("update chapters set state = 'failed', error = 'lost' where id = $1 returning 1", chapter);
        Assert.Contains(Heading, await HtmlAsync(kit, page, who));
        await kit.SqlAsync<int>("update chapters set state = 'voices', error = null where id = $1 returning 1", chapter);
        await kit.WorkAsync();
        Assert.NotNull((await kit.ReadAsync(chapter)).PlaySeconds);
        Assert.DoesNotContain(Heading, await HtmlAsync(kit, page, who));
    }

    [Fact]
    public async Task A_long_text_shows_its_first_lines_only_and_comes_whole_in_pages_to_its_owner_only()
    {
        await using var kit = await StudioKit.StartAsync(German(), claude: true);
        var who = kit.Owner.Token;
        var other = await kit.App.AddPersonAsync("Test Other", "member");
        var chapter = await LongAsync(kit);

        foreach (var url in new[] { "/chapters/" + chapter, "/parts/chapters/" + chapter })
        {
            var html = await HtmlAsync(kit, url, who);
            // shown are the first lines; the base writes the first page of the whole text into a template with the page, never more
            var shown = Regex.Replace(html, "<template[^>]*>.*?</template>", "", RegexOptions.Singleline);
            Assert.Contains("Satz 6:", shown);
            Assert.DoesNotContain("Satz 7:", shown);
            Assert.Contains("Satz 7:", html);
            Assert.DoesNotContain("Satz 201:", html);
            Assert.DoesNotContain("Schlusswort", html);
            Assert.Contains("/parts/chapters/" + chapter + "/text?open=1", html);
        }

        var text = "";
        var next = "/parts/chapters/" + chapter + "/text";
        var pages = 0;
        while (next.Length > 0)
        {
            var response = await GetAsync(kit, next, who);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            var bytes = Regex.Match(response.Headers.GetValues("X-Base-Counts").Single(), @"bytes=(\d+)").Groups[1].Value;
            Assert.True(int.Parse(bytes) <= 100_000, next + " writes " + bytes);
            text += html;
            next = Regex.Match(html, "data-part=\"([^\"]+)\"").Groups[1].Value.Replace("&amp;", "&", StringComparison.Ordinal);
            Assert.True(++pages < 40);
        }
        Assert.True(pages > 1);
        Assert.Equal(Enumerable.Range(1, 900), Regex.Matches(text, @"Satz (\d+):").Select(m => int.Parse(m.Groups[1].Value)));
        Assert.Contains("Schlusswort.", text);

        // without script the link opens a page of its own with the text and the way back
        var request = kit.App.Get("/parts/chapters/" + chapter + "/text?open=1", who);
        request.Headers.Add("Accept", "text/html");
        var alone = await (await kit.App.Client.SendAsync(request, TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("<html", alone);
        Assert.Contains("href=\"/chapters/" + chapter + "\"", alone);

        foreach (var url in new[] { "/parts/chapters/" + chapter + "/text", "/parts/chapters/" + chapter + "/text?open=1", "/parts/chapters/" + chapter + "/text?after=200" })
            Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(kit, url, other.Token)).StatusCode);
    }
}
