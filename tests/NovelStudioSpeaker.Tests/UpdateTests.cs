using System.Security.Cryptography;

namespace NovelStudio.Speaker.Tests;

public class UpdateTests : IDisposable
{
    private readonly Temp _temp = new();
    private readonly byte[] _new = RandomNumberGenerator.GetBytes(10_000);
    private readonly string _sha;
    private string _version = "2.0";
    private byte[] _sent;
    private int _status = 200;
    private readonly FakeServer _app;

    public UpdateTests()
    {
        _sent = _new;
        _sha = Convert.ToHexStringLower(SHA256.HashData(_new));
        _app = new FakeServer(a => a.Path switch
        {
            "/api/worker/v1/program" => Answer.Json($$"""{"version":"{{_version}}","sha256":"{{_sha}}","size":{{_new.Length}}}""", _status),
            "/api/worker/v1/program/file" => new Answer(200, _sent),
            _ => new Answer(404),
        });
        Directory.CreateDirectory(_temp.Folders.Install);
        File.WriteAllText(_temp.Folders.Exe, "old");
    }

    public void Dispose()
    {
        _app.Dispose();
        _temp.Dispose();
    }

    private Updater Make() => new(new AppClient(_app.Url), _temp.Folders, "1.0", _temp.Folders.Exe, new Log(_temp.Path));

    [Fact]
    public async Task Another_version_is_fetched_checked_and_takes_the_name()
    {
        var updater = Make();
        Assert.True(await updater.FetchAsync("cak_k", CancellationToken.None));
        Assert.All(_app.Asked, a => Assert.Equal("Bearer cak_k", a.Authorization));
        updater.Apply();
        Assert.Equal(_new, File.ReadAllBytes(_temp.Folders.Exe));
        Updater.Tidy(_temp.Folders.Exe);
        Assert.False(File.Exists(_temp.Folders.Exe + ".old"));
    }

    [Fact]
    public async Task The_same_version_and_an_app_without_a_program_change_nothing()
    {
        _version = "1.0";
        Assert.False(await Make().FetchAsync("cak_k", CancellationToken.None));
        _status = 404;
        Assert.False(await Make().FetchAsync("cak_k", CancellationToken.None));
    }

    [Fact]
    public async Task A_file_that_does_not_match_is_thrown_away()
    {
        _sent = RandomNumberGenerator.GetBytes(_new.Length);
        Assert.False(await Make().FetchAsync("cak_k", CancellationToken.None));
        Assert.False(File.Exists(Path.Combine(_temp.Folders.Cache, "update.exe")));
        Assert.Equal("old", File.ReadAllText(_temp.Folders.Exe));
    }

    [Fact]
    public async Task A_401_is_asked_once()
    {
        _status = 401;
        var client = new AppClient(_app.Url);
        await Assert.ThrowsAsync<RefusedException>(() => client.ProgramAsync("cak_k", CancellationToken.None));
        await Assert.ThrowsAsync<RefusedException>(() => client.StateAsync("cak_k", "pc", "1", "setup"));
        Assert.Single(_app.Asked);
    }
}
