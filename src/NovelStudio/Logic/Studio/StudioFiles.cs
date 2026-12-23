namespace NovelStudio.Studio;

/// <summary>
/// Where the sound files lie: <c>BASE_DATA/novel/&lt;story&gt;/&lt;hash&gt;.flac</c> (the play: <c>.m4a</c>) and, while a worker is sending, <c>BASE_DATA/novel/tasks/&lt;task&gt;/&lt;name&gt;</c>.
/// Every path is made of ids, hashes and checked names, never of text a person typed.
/// </summary>
public sealed class StudioFiles(string root)
{
    public string Root { get; } = Path.GetFullPath(root);

    public string Story(Guid story) => Path.Combine(Root, story.ToString("N"));
    public string Sound(Guid story, string hash) => Path.Combine(Story(story), Checked(hash) + ".flac");
    public string Play(Guid story, string hash) => Path.Combine(Story(story), Checked(hash) + ".m4a");
    public string Tasks => Path.Combine(Root, "tasks");
    public string Task(Guid task) => Path.Combine(Tasks, task.ToString("N"));
    public string TaskFile(Guid task, string name) => Path.Combine(Task(task), IsName(name) ? name : throw new ArgumentException("Not a file name.", nameof(name)));

    /// <summary><c>[a-z0-9-]{1,60}</c>, what a worker may call a file.</summary>
    public static bool IsName(string? name) => name is { Length: >= 1 and <= 60 } && name.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');

    public static bool IsHash(string? hash) => hash is { Length: 64 } && hash.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    private static string Checked(string hash) => IsHash(hash) ? hash : throw new ArgumentException("Not a hash.", nameof(hash));

    public void DropTask(Guid task)
    {
        if (Directory.Exists(Task(task))) Directory.Delete(Task(task), recursive: true);
    }
}
