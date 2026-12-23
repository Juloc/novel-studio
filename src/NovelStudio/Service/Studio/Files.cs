using Base.Core;
using Base.Service;

namespace NovelStudio.Studio;

/// <summary>A file the person may hear: where it lies and what it is.</summary>
public sealed record SoundFile(string Path, string ContentType, string? Name = null);

internal static class Sounds
{
    public static Result<SoundFile> Of(string path, string type) => File.Exists(path) ? new SoundFile(path, type) : Error.NotFound();
}

/// <summary>The sound of one piece, only for its owner.</summary>
[NoTool("a file for the player")]
public sealed class ReadPieceSound(StudioFiles files) : Service<Guid, SoundFile>
{
    public override ServiceInfo Info => new(Op.Read, Words.ReadPermission);

    protected override async ValueTask<Result<SoundFile>> Run(Call<Guid> c)
    {
        var rows = await c.Sql.QueryAsync("""
            select s.id, p.sound from pieces p join chapters c on c.id = p.chapter_id join stories s on s.id = c.story_id
            where p.id = $1 and s.user_id = $2 and p.sound is not null
            """, static r => (Story: r.GetGuid(0), Hash: r.GetString(1)), c.Ct, c.In, c.UserId);
        return rows.Count == 1 ? Sounds.Of(files.Sound(rows[0].Story, rows[0].Hash), "audio/flac") : Error.NotFound();
    }
}

/// <summary>A calm clip of a figure, to choose a voice by ear.</summary>
[NoTool("a file for the player")]
public sealed class ReadClipSound(StudioFiles files) : Service<ClipChoice, SoundFile>
{
    public override ServiceInfo Info => new(Op.Read, Words.ReadPermission);

    protected override async ValueTask<Result<SoundFile>> Run(Call<ClipChoice> c)
    {
        var rows = await c.Sql.QueryAsync("""
            select s.id, s.language, f.voice from figures f join stories s on s.id = f.story_id where f.id = $1 and s.user_id = $2
            """, static r => (Story: r.GetGuid(0), Language: r.GetString(1), Voice: r.GetString(2)), c.Ct, c.In.Figure, c.UserId);
        return rows.Count == 1 ? Sounds.Of(files.Sound(rows[0].Story, Voices.ClipHash(rows[0].Language, rows[0].Voice, Words.Calm, c.In.Seed)), "audio/flac") : Error.NotFound();
    }
}

/// <summary>The finished audio play of a chapter, only for its owner.</summary>
[NoTool("a file for the player")]
public sealed class ReadPlayFile(StudioFiles files) : Service<Guid, SoundFile>
{
    public override ServiceInfo Info => new(Op.Read, Words.ReadPermission);

    protected override async ValueTask<Result<SoundFile>> Run(Call<Guid> c)
    {
        var rows = await c.Sql.QueryAsync("""
            select s.id, y.hash, c.title from chapters c join stories s on s.id = c.story_id join plays y on y.id = c.play_id where c.id = $1 and s.user_id = $2
            """, static r => (Story: r.GetGuid(0), Hash: r.GetString(1), Title: r.GetString(2)), c.Ct, c.In, c.UserId);
        if (rows.Count != 1) return Error.NotFound();
        var found = Sounds.Of(files.Play(rows[0].Story, rows[0].Hash), "audio/mp4");
        return found.Ok ? found.Value with { Name = string.Join(' ', rows[0].Title.Split(Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToArray(), StringSplitOptions.RemoveEmptyEntries)) + ".m4b" } : found;
    }
}
