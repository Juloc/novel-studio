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

    private static object Amount(long done, long total) => new { done, total };

    [Fact]
    public async Task The_numbers_of_the_setup_are_checked_and_kept_only_during_it()
    {
        await using var kit = await StudioKit.StartAsync();
        var parts = new { libraries = Amount(3, 30), install = Amount(0, 47), models = Amount(10, 100) };
        async Task<HttpStatusCode> Post(object body) => (await kit.DoorAsync(HttpMethod.Post, "/state", JsonContent.Create(body))).StatusCode;
        object Setup(object? parts = null, object? percent = null, object? speed = null, object? left = null) => new { name = "PC", version = "1", phase = "setup", parts, percent, speed, left };
        async Task<SpeakingProgram> Read() => Assert.Single((await kit.AsAsync(kit.Admin.Token, kit.Service<ReadSpeakers>(), default)).Value);

        foreach (var bad in new[]
        {
            Setup(parts: new { libraries = Amount(1, 2), install = Amount(1, 2) }),                              // one is missing
            Setup(parts: new { libraries = Amount(1, 2), install = Amount(1, 2), coffee = Amount(1, 2) }),       // one is unknown
            Setup(parts: new { libraries = Amount(1, 2), install = Amount(1, 2), models = Amount(1, 2), coffee = Amount(1, 2) }),
            Setup(parts: new { libraries = Amount(3, 2), install = Amount(1, 2), models = Amount(1, 2) }),       // more done than there is
            Setup(parts: new { libraries = Amount(-1, 2), install = Amount(1, 2), models = Amount(1, 2) }),
            Setup(parts: new { libraries = Amount(1, 20_000_000_000_000), install = Amount(1, 2), models = Amount(1, 2) }),
            Setup(parts: new { libraries = new { done = 1 }, install = Amount(1, 2), models = Amount(1, 2) }),
            Setup(percent: 101), Setup(percent: -1), Setup(speed: -1), Setup(speed: 1e12), Setup(left: -1), Setup(left: 1e9),
        })
            Assert.Equal(HttpStatusCode.BadRequest, await Post(bad));

        Assert.Equal(HttpStatusCode.NoContent, await Post(Setup(parts, percent: 42.7, speed: 64_000_000.5, left: 480.2)));
        var program = await Read();
        Assert.Equal([3L, 30, 0, 47, 10, 100], program.Parts!);
        Assert.Equal((42, 64_000_000L, 481L), (program.Percent!.Value, program.Speed!.Value, program.Left!.Value));

        // a report of an older program, without them: they are gone, not the old ones
        Assert.Equal(HttpStatusCode.NoContent, await Post(State("setup", step: "models", done: 1, total: 2)));
        program = await Read();
        Assert.Equal(("models", (long[]?)null, (int?)null, (long?)null, (long?)null), (program.Step, program.Parts, program.Percent, program.Speed, program.Left));

        // outside the setup they are not kept
        Assert.Equal(HttpStatusCode.NoContent, await Post(new { name = "PC", version = "1", phase = "working", parts, percent = 42, speed = 1, left = 1 }));
        program = await Read();
        Assert.Equal(((long[]?)null, (int?)null, (long?)null, (long?)null), (program.Parts, program.Percent, program.Speed, program.Left));
    }

    [Fact]
    public async Task Now_shows_what_this_program_speaks_and_at_most_three_next()
    {
        await using var kit = await StudioKit.StartAsync(ai: new StandInAi());
        async Task<JsonElement> Now(string? key = null) => await (await kit.DoorAsync(HttpMethod.Get, "/now", key: key)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.Unauthorized, (await kit.DoorAsync(HttpMethod.Get, "/now", key: "")).StatusCode);
        var other = await kit.ConnectAsync(47801, scope: "something");
        Assert.Equal(HttpStatusCode.Unauthorized, (await kit.DoorAsync(HttpMethod.Get, "/now", key: other.Key)).StatusCode);
        var empty = await Now();
        Assert.Equal((JsonValueKind.Null, 0), (empty.GetProperty("current").ValueKind, empty.GetProperty("next").GetArrayLength()));

        for (var i = 1; i <= 5; i++) await kit.CreateAsync($"Der {i}. Morgen war grau.\n„Komm“, sagte Mira.\n");
        await kit.RunJobsAsync();
        var waiting = await Now();
        Assert.Equal((JsonValueKind.Null, 3), (waiting.GetProperty("current").ValueKind, waiting.GetProperty("next").GetArrayLength()));

        var taken = await (await kit.TakeAsync()).Content.ReadFromJsonAsync<JsonElement>();
        var now = await Now();
        var current = now.GetProperty("current");
        Assert.Equal(("Die Brücke", "Kapitel 1", 0), (current.GetProperty("novel").GetString(), current.GetProperty("chapter").GetString(), current.GetProperty("done").GetInt32()));
        Assert.True(current.GetProperty("total").GetInt32() > 0);
        Assert.Equal(["novel", "chapter", "done", "total"], current.EnumerateObject().Select(p => p.Name));
        Assert.All(now.GetProperty("next").EnumerateArray(), n => Assert.Equal(["novel", "chapter", "total"], n.EnumerateObject().Select(p => p.Name)));

        // the task another program holds is that program's
        var second = await kit.ConnectAsync(47802);
        Assert.Equal(JsonValueKind.Null, (await Now(second.Key)).GetProperty("current").ValueKind);
        // a lease that ran out is nobody's
        await kit.SqlAsync("update worker_tasks set lease_until = now() - interval '1 minute' where lease = $1", taken.GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, (await Now()).GetProperty("current").ValueKind);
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
