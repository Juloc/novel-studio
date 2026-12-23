namespace NovelStudio.Speaker.Tests;

/// <summary>Which folder is used, when a folder of our own is made inside, what is refused, and that only ours is changed or removed.</summary>
public class FolderTests : IDisposable
{
    private readonly Temp _temp = new();
    private long _free = 100L << 30;
    private bool _fixed = true;
    private readonly List<string> _protected = [];

    public void Dispose() => _temp.Dispose();

    private string At(params string[] parts) => Path.Combine([_temp.Path, .. parts]);

    private FolderRules Rules() => new(_ => (_fixed, _free, 500L << 30), [At("windows"), At("programs")], [At("documents")]);

    private string With(string folder, params string[] files)
    {
        Directory.CreateDirectory(folder);
        foreach (var file in files) File.WriteAllText(Path.Combine(folder, file), "x");
        return folder;
    }

    private void Protect(string folder)
    {
        _protected.Add(folder);
        Directory.CreateDirectory(folder);
    }

    [Fact]
    public void An_empty_folder_or_a_new_one_is_used_itself()
    {
        var empty = With(At("empty"));
        Assert.Equal((empty, false, FolderRefusal.None), Of(Rules().Plan(empty)));
        Assert.Equal((At("new"), true, FolderRefusal.None), Of(Rules().Plan(At("new") + Path.DirectorySeparatorChar)));
    }

    private static (string, bool, FolderRefusal) Of(FolderPlan p) => (p.Path, p.Made, p.Refusal);

    [Fact]
    public void In_a_folder_that_holds_something_or_is_a_place_of_the_person_a_folder_of_our_own_is_made()
    {
        var full = With(At("photos"), "a.jpg");
        Assert.Equal((Path.Combine(full, FolderRules.Name), true, FolderRefusal.None), Of(Rules().Plan(full)));
        var documents = With(At("documents"));
        Assert.Equal(Path.Combine(documents, FolderRules.Name), Rules().Plan(documents).Path);
        var root = Path.GetPathRoot(_temp.Path)!;
        Assert.Equal(Path.Combine(root, FolderRules.Name), Rules().Plan(root).Path);
    }

    [Fact]
    public void Refused_with_a_reason()
    {
        Assert.Equal(FolderRefusal.SystemFolder, Rules().Plan(At("windows")).Refusal);
        Assert.Equal(FolderRefusal.SystemFolder, Rules().Plan(At("programs", "deeper")).Refusal);
        Assert.Equal(FolderRefusal.NotFixed, Rules().Plan(@"\\server\share").Refusal);
        Assert.Equal(FolderRefusal.TooLong, Rules().Plan(At(new string('x', 120))).Refusal);
        With(At("taken", FolderRules.Name), "other.txt");
        Assert.Equal(FolderRefusal.OtherFiles, Rules().Plan(At("taken")).Refusal);
        With(At("isfile"), "f");
        Assert.Equal(FolderRefusal.OtherFiles, Rules().Plan(At("isfile", "f")).Refusal);
        _free = 10L << 30;
        Assert.Equal(FolderRefusal.TooSmall, Rules().Plan(At("new")).Refusal);
        _fixed = false;
        Assert.Equal(FolderRefusal.NotFixed, Rules().Plan(At("new")).Refusal);
    }

    [Fact]
    public void Nothing_inside_or_around_the_folder_in_use_is_taken()
    {
        var current = With(At("now"), "x");
        Assert.Equal(FolderRefusal.OtherFiles, Rules().Plan(Path.Combine(current, "python"), 0, current).Refusal);
        Assert.Equal(FolderRefusal.None, Rules().Plan(current, 0, current).Refusal);
    }

    [Fact]
    public void Rights_are_set_only_on_our_own_folder()
    {
        var foreign = With(At("foreign"), "a.txt");
        Assert.Throws<UnauthorizedAccessException>(() => FolderRules.Claim(foreign, false, false, Protect));
        Assert.Empty(_protected);
        FolderRules.Claim(At("mine"), false, true, Protect);
        FolderRules.Claim(At("mine"), false, true, Protect);
        Assert.Equal([At("mine"), At("mine")], _protected);
        Assert.True(FolderRules.IsOurs(At("mine")));
    }

    [Fact]
    public void Only_ours_is_removed()
    {
        // a folder the program made goes with its contents
        FolderRules.Claim(At("made"), false, true, Protect);
        With(At("made", "python"), "p");
        FolderRules.Remove(At("made"));
        Assert.False(Directory.Exists(At("made")));
        // an empty folder of the person that was chosen stays, and what was put into it later too
        var chosen = With(At("chosen"));
        FolderRules.Claim(chosen, false, false, Protect);
        With(At("chosen", "models"), "m");
        File.WriteAllText(At("chosen", "note.txt"), "x");
        FolderRules.Remove(chosen);
        Assert.Equal([At("chosen", "note.txt")], Directory.GetFileSystemEntries(chosen));
        // a folder that is not ours: the uninstall leaves everything in it
        var folders = _temp.Folders with { Large = With(At("foreign"), "a.txt") };
        With(At("foreign", "python"), "p");
        folders.RemoveData();
        Assert.True(File.Exists(At("foreign", "python", "p")));
    }

    [Fact]
    public void The_folder_of_an_older_version_stays_usable_and_ours()
    {
        var old = At(FolderRules.Legacy);
        With(Path.Combine(old, "python"), "p");
        With(Path.Combine(old, "models"), "m");
        Assert.True(FolderRules.IsOurs(old));
        Assert.Equal(old, Rules().Plan(old).Path);
        FolderRules.Claim(old, true, false, Protect);
        (_temp.Folders with { Large = old, Trusted = true }).RemoveData();
        Assert.False(Directory.Exists(old));
    }

    [Fact]
    public void The_drive_with_the_most_room_is_offered()
    {
        Assert.Equal(Path.Combine("E:\\", FolderRules.Name), FolderRules.Suggest([new("C:\\", 1), new("E:\\", 9)]));
        Assert.Null(FolderRules.Suggest([]));
    }
}
