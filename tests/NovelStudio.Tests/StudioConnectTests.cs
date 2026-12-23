using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Service;
using Base.Web;
using NovelStudio.Studio;

namespace NovelStudio.Tests;

/// <summary>The whole connect of a program on a PC (CONTRACT-03): the app's own consent page, the code back to a loopback address, the exchange, and the key at the worker door.</summary>
public sealed class StudioConnectTests
{
    private const string Back = "http://127.0.0.1:47999/back", State = "state-made-up-0123456789", Verifier = "verifier-made-up-0123456789-abcdefghijklmnopqrstuvwxyz";

    private static readonly string Challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Link(string back = Back, string want = "speak", string name = "Novel Studio (Test <PC>)", string more = "") =>
        $"/settings/worker/connect?app={Uri.EscapeDataString(name)}&return={Uri.EscapeDataString(back)}&want={Uri.EscapeDataString(want)}&state={State}&code_challenge={Challenge}&code_challenge_method=S256{more}";

    private static async Task<(HttpStatusCode Status, string Html)> ShowAsync(StudioKit kit, string url, string token)
    {
        var shown = await kit.App.Client.SendAsync(kit.App.Get(url, token));
        return (shown.StatusCode, await shown.Content.ReadAsStringAsync());
    }

    // the press of a button: the form token of the page, the button, and the confirmation the form carries
    private static async Task<HttpResponseMessage> PressAsync(StudioKit kit, string url, string token, string button, bool confirmed = true)
    {
        var (_, html) = await ShowAsync(kit, Link(), kit.Admin.Token);
        var form = Regex.Match(html, "name=\"" + RequestChecks.TokenField + "\" value=\"([^\"]+)\"");
        Assert.True(form.Success, "the page has no form token");
        var post = kit.App.Get(url, token);
        post.Method = HttpMethod.Post;
        post.Headers.Add("Origin", "http://localhost");
        var fields = new Dictionary<string, string> { [RequestChecks.TokenField] = WebUtility.HtmlDecode(form.Groups[1].Value), ["do"] = button };
        if (confirmed) fields[StepUpRule.ButtonField] = "connect.grant";
        post.Content = new FormUrlEncodedContent(fields);
        return await kit.App.Client.SendAsync(post);
    }

    // where the answer sends the browser: a redirect, or the address in the page that goes on
    private static async Task<string> GoneToAsync(HttpResponseMessage response) =>
        response.Headers.Location?.ToString() ?? Regex.Match(response.Headers.TryGetValues("Refresh", out var refresh) ? refresh.First() + " " : WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), "http://127\\.0\\.0\\.1:47999/back\\?[^\"'< ]+").Value;

    private static Task<long> CodesAsync(StudioKit kit) => kit.SqlAsync<long>("select count(*) from connect_codes")!;

    [Fact]
    public async Task A_program_connects_through_the_page_and_its_key_opens_the_door()
    {
        await using var kit = await StudioKit.StartAsync();
        var (status, html) = await ShowAsync(kit, Link(), kit.Admin.Token);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("Test &lt;PC&gt;", html);
        Assert.DoesNotContain("127.0.0.1:47999/back", WebUtility.HtmlDecode(Regex.Replace(html, "<form[^>]*>", "")));

        var location = await GoneToAsync(await PressAsync(kit, Link(), kit.Admin.Token, "allow"));
        Assert.Contains("state=" + State, location);
        Assert.Contains("iss=", location);
        var code = Regex.Match(location, "[?&]code=([^&]+)").Groups[1].Value;
        Assert.NotEmpty(code);

        var exchanged = await kit.App.Client.PostAsJsonAsync("/api/connect/token", new Dictionary<string, string> { ["code"] = Uri.UnescapeDataString(code), ["code_verifier"] = Verifier, ["return"] = Back });
        Assert.Equal(HttpStatusCode.OK, exchanged.StatusCode);
        var granted = await exchanged.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["speak"], granted.GetProperty("scopes").EnumerateArray().Select(s => s.GetString()));
        var key = granted.GetProperty("key").GetString()!;

        Assert.Equal(HttpStatusCode.NoContent, (await kit.TakeAsync(key)).StatusCode);
        Assert.Equal(1L, await kit.SqlAsync<long>("select count(*) from speaking_programs p join connected_apps a on a.id = p.app_id where a.origin = 'http://127.0.0.1:47999'"));
        // the program takes its own access back: the door is shut
        var bye = new HttpRequestMessage(HttpMethod.Delete, "/api/connect/me");
        bye.Headers.Authorization = new("Bearer", key);
        Assert.Equal(HttpStatusCode.NoContent, (await kit.App.Client.SendAsync(bye)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await kit.TakeAsync(key)).StatusCode);
    }

    [Fact]
    public async Task A_link_that_is_not_the_programs_makes_no_code()
    {
        await using var kit = await StudioKit.StartAsync();
        string[] bad =
        [
            Link("http://192.0.2.9:47999/back"), Link("http://app.example.com:47999/back"), Link("http://127.0.0.1:47799/back"), Link("http://127.0.0.1:48800/back"), Link("http://127.0.0.1:8080/back"),
            Link("http://127.0.0.1:47999/other"), Link("http://127.0.0.1:47999/back?x=1"), Link("http://localhost:47999/back"), Link("https://127.0.0.1:47999/back"), Link("http://127.1:47999/back"),
            Link(want: "speak tools"), Link(want: "speak,speak"), Link(want: "tools"), Link(name: ""), Link(more: "&newKey=1"), Link(more: "&client_id=x"), Link(more: "&newKey=1&newKey=1"),
            Link(more: "&want=speak"), Link(more: "&return=" + Uri.EscapeDataString(Back)), Link(more: "&state=" + State), "/settings/worker/connect",
        ];
        foreach (var url in bad)
        {
            Assert.True((await ShowAsync(kit, url, kit.Admin.Token)).Status == HttpStatusCode.BadRequest, url);
            var pressed = await PressAsync(kit, url, kit.Admin.Token, "allow");
            Assert.True(pressed.StatusCode == HttpStatusCode.BadRequest, url);
        }
        Assert.Equal(0L, await CodesAsync(kit));
    }

    [Fact]
    public async Task A_member_is_refused_deny_says_so_and_a_post_without_the_press_grants_nothing()
    {
        await using var kit = await StudioKit.StartAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await ShowAsync(kit, Link(), kit.Owner.Token)).Status);

        await PressAsync(kit, Link(), kit.Admin.Token, "allow", confirmed: false);
        Assert.Equal(0L, await CodesAsync(kit));

        var location = await GoneToAsync(await PressAsync(kit, Link(), kit.Admin.Token, "deny"));
        Assert.Contains("error=access_denied", location);
        Assert.DoesNotContain("code=", location);
        Assert.Equal(0L, await CodesAsync(kit));
    }
}
