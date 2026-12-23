namespace NovelStudio.Speaker.Tests;

/// <summary>"Verschieben": whole or not at all, also when it is broken off.</summary>
public class MoveTests : IDisposable
{
    private readonly Temp _temp = new();
    private readonly string _from, _to, _file;
    private readonly Settings _settings;

    public MoveTests()
    {
        _from = Path.Combine(_temp.Path, "old");
        _to = Path.Combine(_temp.Path, "new");
        _file = Path.Combine(_temp.Path, "settings.json");
        FolderRules.Claim(_from, false, true, f => Directory.CreateDirectory(f));
        foreach (var part in new[] { "python", "models" })
        {
            Directory.CreateDirectory(Path.Combine(_from, part, "deep"));
            File.WriteAllText(Path.Combine(_from, part, "deep", "f"), part);
        }
        FolderRules.Claim(_to, false, true, f => Directory.CreateDirectory(f));
        _settings = new Settings { Large = _from, MadeFolder = true };
    }

    public void Dispose() => _temp.Dispose();

    private bool Whole(string folder) => File.Exists(Path.Combine(folder, "python", "deep", "f")) && File.Exists(Path.Combine(folder, "models", "deep", "f"));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Everything_goes_over_and_the_old_folder_goes(bool sameDrive)
    {
        await FolderMove.RunAsync(_settings, _file, _from, _to, true, sameDrive, (_, _) => { }, CancellationToken.None);
        Assert.True(Whole(_to));
        Assert.False(Directory.Exists(_from));
        Assert.Equal((_to, null), (_settings.Large, _settings.MoveFrom));
        Assert.Equal(_to, Settings.Load(_file).Large);
    }

    [Fact]
    public async Task A_copy_that_is_broken_off_leaves_the_old_folder_whole()
    {
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FolderMove.RunAsync(_settings, _file, _from, _to, true, false, (_, _) => stop.Cancel(), stop.Token));
        Assert.True(Whole(_from));
        Assert.False(Directory.Exists(Path.Combine(_to, "python")) || Directory.Exists(Path.Combine(_to, "models")));
        Assert.Equal((_from, null), (_settings.Large, _settings.MoveFrom));
    }

    [Theory]
    [InlineData(true)]       // some folders were renamed already
    [InlineData(false)]      // a copy was half made
    public void The_next_start_puts_the_old_folder_back_together(bool renamed)
    {
        // as if the PC went off in the middle
        (_settings.MoveFrom, _settings.MoveTo) = (_from, _to);
        if (renamed) Directory.Move(Path.Combine(_from, "python"), Path.Combine(_to, "python"));
        else Directory.CreateDirectory(Path.Combine(_to, "python", "half"));
        FolderMove.Recover(_settings, _file);
        Assert.True(Whole(_from));
        Assert.False(Directory.Exists(Path.Combine(_to, "python")));
        Assert.Null(_settings.MoveFrom);
    }

    [Fact]
    public void After_the_switch_the_next_start_only_clears_the_old_one_away()
    {
        Directory.Move(Path.Combine(_from, "models"), Path.Combine(_to, "models"));
        (_settings.MoveFrom, _settings.MoveTo, _settings.MoveDone, _settings.Large) = (_from, _to, true, _to);
        FolderMove.Recover(_settings, _file);
        Assert.False(Directory.Exists(_from));
        Assert.True(Directory.Exists(Path.Combine(_to, "models")));
    }

    [Fact]
    public async Task A_folder_that_is_held_for_a_moment_is_renamed_all_the_same()
    {
        if (!OperatingSystem.IsWindows()) return;       // only Windows refuses to rename a folder with an open file
        var held = File.Open(Path.Combine(_from, "python", "deep", "f"), FileMode.Open, FileAccess.Read, FileShare.None);
        var move = FolderMove.RunAsync(_settings, _file, _from, _to, true, true, (_, _) => { }, CancellationToken.None);
        await Task.Delay(1200);
        held.Dispose();
        await move;
        Assert.True(Whole(_to));
        Assert.Equal(_to, _settings.Large);
    }

    [Fact]
    public void An_old_folder_that_is_held_does_not_undo_the_move_and_goes_later()
    {
        if (!OperatingSystem.IsWindows()) return;
        Directory.Move(Path.Combine(_from, "models"), Path.Combine(_to, "models"));
        (_settings.MoveFrom, _settings.MoveTo, _settings.MoveDone, _settings.Large) = (_from, _to, true, _to);
        using (File.Open(Path.Combine(_from, "python", "deep", "f"), FileMode.Open, FileAccess.Read, FileShare.None))
            FolderMove.Recover(_settings, _file);
        Assert.NotNull(_settings.MoveFrom);
        FolderMove.Recover(_settings, _file);
        Assert.False(Directory.Exists(_from));
        Assert.Null(_settings.MoveFrom);
    }

    [Fact]
    public void While_the_old_drive_is_missing_nothing_is_done()
    {
        (_settings.MoveFrom, _settings.MoveTo) = (Path.Combine(_temp.Path, "gone"), _to);
        Directory.CreateDirectory(Path.Combine(_to, "python"));
        FolderMove.Recover(_settings, _file);
        Assert.True(Directory.Exists(Path.Combine(_to, "python")));
        Assert.NotNull(_settings.MoveFrom);
    }
}
