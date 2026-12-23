namespace NovelStudio.Speaker.Tests;

public class ScreenTests
{
    [Theory]
    [InlineData(3, false, false, false, true)]       // a 3D game
    [InlineData(2, false, false, false, true)]
    [InlineData(4, false, false, false, true)]       // a presentation
    [InlineData(5, true, false, false, true)]        // a borderless game, a film
    [InlineData(5, true, true, false, false)]        // only maximised
    [InlineData(5, true, false, true, false)]        // the desktop
    [InlineData(5, false, false, false, false)]
    [InlineData(1, true, false, false, false)]       // the locked screen
    public void What_counts_as_full_screen(int state, bool covers, bool titled, bool shell, bool busy) =>
        Assert.Equal(busy, FullScreen.Busy(state, covers, titled, shell));

    [Fact]
    public void The_gate_opens_one_minute_after_and_an_override_ends_with_the_full_screen()
    {
        var clock = new Clock();
        var gate = new GameGate(clock);
        Assert.False(gate.Update(false));
        Assert.True(gate.Update(true));
        Assert.True(gate.Update(false));
        clock.Add(TimeSpan.FromSeconds(50));
        Assert.True(gate.Update(false));
        Assert.True(gate.Update(true));       // back in the game: the minute starts again
        Assert.True(gate.Update(false));
        clock.Add(GameGate.After);
        Assert.False(gate.Update(false));
        Assert.True(gate.Update(true));
        gate.GoOnAnyway();
        Assert.False(gate.Update(true));
        Assert.False(gate.Update(false));
        Assert.True(gate.Update(true));
    }

    [Fact]
    public void The_drive_with_the_most_room_is_chosen_and_a_full_one_cannot_be()
    {
        var (items, chosen) = Drives.Offer(new Texts(true), [new("E:\\", 239L << 30), new("C:\\", 126L << 30), new("D:\\", 24_000_000_000)]);
        Assert.Equal(["C:\\", "D:\\", "E:\\"], items.Select(i => i.Root));
        Assert.Equal([true, false, true], items.Select(i => i.Selectable));
        Assert.Equal("E:\\", chosen);
        Assert.Equal("E: · 239 GB frei", items[2].Label);
        Assert.Null(Drives.Offer(new Texts(true), [new("C:\\", 1)]).Chosen);
    }

    [Fact]
    public void Beside_the_small_data_on_its_own_drive_else_a_folder_at_the_top()
    {
        var data = Path.Combine(Path.GetTempPath(), "data");
        Assert.Equal(data, Drives.LargeFolder(data, Path.GetPathRoot(data)!));
        Assert.Equal(Path.Combine("Q:\\", "NovelStudioSpeaker"), Drives.LargeFolder(data, "Q:\\"));
    }

    [Fact]
    public void Windows_locks_and_opens_the_key()
    {
        if (!OperatingSystem.IsWindows()) return;
        var store = new Dpapi();
        var locked = store.Protect("cak_value"u8.ToArray());
        Assert.DoesNotContain("cak_value", System.Text.Encoding.Latin1.GetString(locked), StringComparison.Ordinal);
        Assert.Equal("cak_value"u8.ToArray(), store.Unprotect(locked));
    }

    [Fact]
    public void A_folder_on_a_drive_is_for_this_user_only()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var temp = new Temp();
        var folder = Path.Combine(temp.Path, "large");
        Drives.Protect(folder);
        Drives.Protect(folder);
        var rules = System.IO.FileSystemAclExtensions.GetAccessControl(new DirectoryInfo(folder));
        Assert.True(rules.AreAccessRulesProtected);
        Assert.Equal(3, rules.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Count);
        Assert.True(Drives.Same(rules, rules));

        // somebody else may write there: seen and put right
        var everyone = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.WorldSid, null);
        rules.AddAccessRule(new(everyone, System.Security.AccessControl.FileSystemRights.Modify, System.Security.AccessControl.AccessControlType.Allow));
        System.IO.FileSystemAclExtensions.SetAccessControl(new DirectoryInfo(folder), rules);
        Drives.Protect(folder);
        rules = System.IO.FileSystemAclExtensions.GetAccessControl(new DirectoryInfo(folder));
        Assert.Equal(3, rules.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Count);
    }
}
