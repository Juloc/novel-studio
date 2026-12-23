using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Service;
using Base.Web;

namespace NovelStudio.Tests;

/// <summary>The whole connect of a program on a PC (CONTRACT-03): the consent page, the code back to a loopback address, the exchange, and the key at the worker door.</summary>
public sealed class StudioConnectTests
{
    [Fact]
    public async Task A_program_connects_in_the_browser_and_its_key_opens_the_door()
    {
        await using var kit = await StudioKit.StartAsync();
        const string back = "http://127.0.0.1:47999/back", state = "state-made-up-0123456789", verifier = "verifier-made-up-0123456789-abcdefghijklmnopqrstuvwxyz";
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var url = $"/connect?app={Uri.EscapeDataString("Novel Studio (PC)")}&return={Uri.EscapeDataString(back)}&want=speak&state={state}&code_challenge={challenge}&code_challenge_method=S256";

        var shown = await kit.App.Client.SendAsync(kit.App.Get(url, kit.Admin.Token));
        Assert.Equal(HttpStatusCode.OK, shown.StatusCode);
        var html = await shown.Content.ReadAsStringAsync();
        Assert.Contains("name=\"scope_speak\"", html);
        var form = Regex.Match(html, "name=\"" + RequestChecks.TokenField + "\" value=\"([^\"]+)\"");
        Assert.True(form.Success, "the page has no form token");

        var post = kit.App.Get(url, kit.Admin.Token);
        post.Method = HttpMethod.Post;
        post.Headers.Add("Origin", "http://localhost");
        post.Content = new FormUrlEncodedContent(new Dictionary<string, string> { [RequestChecks.TokenField] = WebUtility.HtmlDecode(form.Groups[1].Value), ["do"] = "allow", ["scope_speak"] = "1", [StepUpRule.ButtonField] = "connect.grant" });
        var allowed = await kit.App.Client.SendAsync(post);
        var location = allowed.Headers.Location?.ToString() ?? Regex.Match(WebUtility.HtmlDecode(await allowed.Content.ReadAsStringAsync()), "http://127\\.0\\.0\\.1:47999/back\\?[^\"'< ]+").Value;
        var code = Regex.Match(location, "[?&]code=([^&]+)").Groups[1].Value;
        Assert.NotEmpty(code);

        var exchanged = await kit.App.Client.PostAsJsonAsync("/api/connect/token", new Dictionary<string, string> { ["code"] = Uri.UnescapeDataString(code), ["code_verifier"] = verifier, ["return"] = back });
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
}
