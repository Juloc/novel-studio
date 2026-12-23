using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using NovelStudio.Studio;

namespace NovelStudio.Tests;

/// <summary>What the program on the PC says and fetches, and the administrator's download of it (docs/PROGRAM.md).</summary>
public sealed class StudioProgramTests
{
    private static object State(string phase = "ready", string name = "PC", string version = "1", string? step = null, long? done = null, long? total = null, string? code = null) =>
        new { name, version, phase, step, done, total, code };

    [Fact]
    public async Task A_state_is_checked_and_kept_beside_the_connection()
    {
        await using var kit = await StudioKit.StartAsync();
        async Task<HttpStatusCode> Post(object body) => (await kit.DoorAsync(HttpMethod.Post, "/state", JsonContent.Create(body))).StatusCode;

        foreach (var bad in new[]
        {
            State(phase: "sleeping"), State(name: ""), State(name: new string('n', 101)), State(name: "a\nb"), State(version: ""), State(version: new string('1', 41)),
            State("setup", step: "coffee"), State("setup", done: -1), State("setup", total: -1), State("problem", code: "broken"), new { name = "PC", version = "1" },
        })
            Assert.Equal(HttpStatusCode.BadRequest, await Post(bad));
        Assert.Equal(HttpStatusCode.BadRequest, (await kit.DoorAsync(HttpMethod.Post, "/state", new StringContent("{\"done\":\"many\"}"))).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, await Post(State("setup", step: "models", done: 42, total: 100, code: "disk_full")));
        var program = Assert.Single((await kit.AsAsync(kit.Admin.Token, kit.Service<ReadSpeakers>(), default)).Value);
        Assert.Equal(("PC", "setup", "models", 42L, 100L, (string?)null), (program.Name, program.Phase, program.Step, program.Done, program.Total, program.Code));
        // what does not belong to the phase is not kept
        Assert.Equal(HttpStatusCode.NoContent, await Post(State("working", step: "models", done: 1, code: "no_card")));
        program = Assert.Single((await kit.AsAsync(kit.Admin.Token, kit.Service<ReadSpeakers>(), default)).Value);
        Assert.Equal(("working", (string?)null, (long?)null, (string?)null), (program.Phase, program.Step, program.Done, program.Code));

        // it goes with its connection
        await kit.SqlAsync("delete from connected_apps");
        Assert.Equal(0L, await kit.SqlAsync<long>("select count(*) from speaking_programs"));
    }

    [Fact]
    public async Task A_build_without_the_program_says_so()
    {
        await using var kit = await StudioKit.StartAsync(program: new SpeakerProgram(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
        foreach (var path in new[] { "/program", "/program/file" })
        {
            var response = await kit.DoorAsync(HttpMethod.Get, path);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("no_program", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        }
        Assert.Equal(HttpStatusCode.NotFound, (await kit.App.Client.SendAsync(kit.App.Get(ProgramRoutes.Download, kit.Admin.Token))).StatusCode);
    }

    [Fact]
    public async Task The_program_is_fetched_by_the_door_and_downloaded_by_an_administrator_only()
    {
        var file = Path.Combine(Path.GetTempPath(), "novel-studio-program-" + Guid.NewGuid().ToString("N"));
        byte[] bytes = [.. "MZ made up"u8];
        await File.WriteAllBytesAsync(file, bytes);
        try
        {
            await using var kit = await StudioKit.StartAsync(program: new SpeakerProgram(file));
            var told = await (await kit.DoorAsync(HttpMethod.Get, "/program")).Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal((bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes))), (told.GetProperty("size").GetInt32(), told.GetProperty("sha256").GetString()));
            Assert.NotEmpty(told.GetProperty("version").GetString()!);
            Assert.Equal(bytes, await (await kit.DoorAsync(HttpMethod.Get, "/program/file")).Content.ReadAsByteArrayAsync());
            Assert.Equal(HttpStatusCode.Unauthorized, (await kit.DoorAsync(HttpMethod.Get, "/program/file", key: "")).StatusCode);

            var nobody = await kit.App.Client.GetAsync(ProgramRoutes.Download);
            Assert.False(nobody.IsSuccessStatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await kit.App.Client.SendAsync(kit.App.Get(ProgramRoutes.Download, kit.Owner.Token))).StatusCode);

            async Task<string?> NameAt(string host)
            {
                var request = kit.App.Get(ProgramRoutes.Download, kit.Admin.Token);
                request.Headers.Host = host;
                var response = await kit.App.Client.SendAsync(request);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal(bytes, await response.Content.ReadAsByteArrayAsync());
                return response.Content.Headers.ContentDisposition!.FileNameStar;
            }
            Assert.Equal("Novel-Studio-Speaker_studio.example.com.exe", await NameAt("studio.example.com"));
            Assert.Equal("Novel-Studio-Speaker_localhost+8080.exe", await NameAt("localhost:8080"));
        }
        finally { File.Delete(file); }
    }
}
