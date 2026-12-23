using System.Text.Json;
using Base.Core;
using Base.Data;

namespace NovelStudio.Studio;

/// <summary>A task the worker holds now.</summary>
public sealed record HeldTask(Guid Id, string Kind, Guid Story, Guid Chapter, string[] Hashes, string Meta);

/// <summary>
/// What a finished task brings (PIPELINE "The worker"): the output is checked against the task, the files it names must be there, then they are moved to their hash and the rows are written.
/// The old audio play goes only when the new one is in its place.
/// </summary>
internal static class TaskResults
{
    private static readonly Error Wrong = Error.Invalid("task.output", "The output does not fit the task.");
    private static readonly Error Missing = Error.Conflict("task.files", "A file named in the output is missing.");

    private sealed record ClipOutput(int Seed, string? File, double Seconds, double Pitch, bool Cut, double Words);
    private sealed record ClipsOutput(List<ClipOutput>? Clips);
    private sealed record ClipMeta(Guid Figure, string Mood, Dictionary<string, string> Hashes);
    private sealed record LineOutput(string? Id, string? File, double Seconds, double Words, string? Heard);
    private sealed record LinesOutput(List<LineOutput>? Lines);
    private sealed record LinesMeta(Dictionary<string, string> Lines);
    private sealed record MixOutput(string? File, double Seconds, double[]? Starts);
    private sealed record MixMeta(string[] Ids);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static bool Number(double v, double max = 1e6) => double.IsFinite(v) && v >= 0 && v <= max;

    public static async Task<Result> StoreAsync(SqlTx tx, StudioFiles files, HeldTask task, JsonElement output, CancellationToken ct)
    {
        try
        {
            return task.Kind switch
            {
                Words.Clip => await ClipsAsync(tx, files, task, output, ct),
                Words.Speak => await LinesAsync(tx, files, task, output, ct),
                _ => await MixAsync(tx, files, task, output, ct),
            };
        }
        catch (JsonException) { return Wrong; }
    }

    // every named file must be a name and be there, before anything is moved
    private static Error? Check(StudioFiles files, Guid task, IEnumerable<string?> names)
    {
        foreach (var name in names)
        {
            if (!StudioFiles.IsName(name)) return Wrong;
            if (!File.Exists(files.TaskFile(task, name!))) return Missing;
        }
        return null;
    }

    private static void Move(StudioFiles files, Guid task, string name, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(files.TaskFile(task, name), to, overwrite: true);
    }

    private static Task SoundAsync(SqlTx tx, Guid story, string hash, double seconds, double words, string heard, CancellationToken ct) => tx.ExecAsync(
        "insert into sounds (story_id, hash, seconds, words, heard) values ($1, $2, $3, $4, $5) on conflict (story_id, hash) do update set seconds = excluded.seconds, words = excluded.words, heard = excluded.heard",
        ct, story, hash, seconds, words, heard).AsTask();

    private static async Task<Result> ClipsAsync(SqlTx tx, StudioFiles files, HeldTask task, JsonElement output, CancellationToken ct)
    {
        var made = output.Deserialize<ClipsOutput>(Json)?.Clips;
        var meta = JsonSerializer.Deserialize<ClipMeta>(task.Meta, Json)!;
        if (made is null || made.Count != meta.Hashes.Count || made.Select(c => c.Seed).Distinct().Count() != made.Count
            || made.Any(c => !meta.Hashes.ContainsKey(c.Seed.ToString()) || !Number(c.Seconds) || !Number(c.Pitch) || !Number(c.Words, 1))
            || made.Select(c => c.File).Distinct().Count() != made.Count) return Wrong;
        if (Check(files, task.Id, made.Select(c => c.File)) is { } error) return error;
        foreach (var c in made)
        {
            var hash = meta.Hashes[c.Seed.ToString()];
            Move(files, task.Id, c.File!, files.Sound(task.Story, hash));
            await SoundAsync(tx, task.Story, hash, c.Seconds, c.Words, "", ct);
            await tx.ExecAsync("""
                insert into voice_clips (figure_id, hash, mood, seed, seconds, pitch, cut, words) values ($1, $2, $3, $4, $5, $6, $7, $8)
                on conflict (figure_id, hash) do update set seconds = excluded.seconds, pitch = excluded.pitch, cut = excluded.cut, words = excluded.words
                """, ct, meta.Figure, hash, meta.Mood, c.Seed, c.Seconds, c.Pitch, c.Cut, c.Words);
        }
        return Result.Success;
    }

    private static async Task<Result> LinesAsync(SqlTx tx, StudioFiles files, HeldTask task, JsonElement output, CancellationToken ct)
    {
        var made = output.Deserialize<LinesOutput>(Json)?.Lines;
        var meta = JsonSerializer.Deserialize<LinesMeta>(task.Meta, Json)!;
        if (made is null || made.Count != meta.Lines.Count || made.Select(l => l.Id).Distinct().Count() != made.Count
            || made.Any(l => l.Id is null || !meta.Lines.ContainsKey(l.Id) || !Number(l.Seconds) || !Number(l.Words, 1))
            || made.Select(l => l.File).Distinct().Count() != made.Count) return Wrong;
        if (Check(files, task.Id, made.Select(l => l.File)) is { } error) return error;
        foreach (var l in made)
        {
            var hash = meta.Lines[l.Id!];
            Move(files, task.Id, l.File!, files.Sound(task.Story, hash));
            var heard = new string([.. (l.Heard ?? "").Where(c => !char.IsControl(c)).Take(2000)]);
            await SoundAsync(tx, task.Story, hash, l.Seconds, l.Words, heard, ct);
        }
        return Result.Success;
    }

    private static async Task<Result> MixAsync(SqlTx tx, StudioFiles files, HeldTask task, JsonElement output, CancellationToken ct)
    {
        var made = output.Deserialize<MixOutput>(Json);
        var meta = JsonSerializer.Deserialize<MixMeta>(task.Meta, Json)!;
        if (made?.Starts is not { } starts || starts.Length != meta.Ids.Length || !starts.All(s => Number(s)) || !Number(made.Seconds)) return Wrong;
        if (Check(files, task.Id, [made.File]) is { } error) return error;
        var hash = task.Hashes[0];
        Move(files, task.Id, made.File!, files.Play(task.Story, hash));
        var old = await tx.QueryAsync("select y.id, y.hash from chapters c join plays y on y.id = c.play_id where c.id = $1", static r => (Id: r.GetGuid(0), Hash: r.GetString(1)), ct, task.Chapter);
        var play = Ids.New();
        await tx.ExecAsync("insert into plays (id, chapter_id, hash, seconds, starts) values ($1, $2, $3, $4, $5::jsonb)", ct,
            play, task.Chapter, hash, made.Seconds, JsonSerializer.Serialize(meta.Ids.Zip(starts).ToDictionary(x => x.First, x => x.Second), Json));
        await tx.ExecAsync("update chapters set play_id = $2 where id = $1", ct, task.Chapter, play);
        if (old.Count == 1)
        {
            await tx.ExecAsync("delete from plays where id = $1", ct, old[0].Id);
            if (old[0].Hash != hash) File.Delete(files.Play(task.Story, old[0].Hash));
        }
        return Result.Success;
    }
}
