using System.Text.Json;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web;
using Npgsql;

namespace NovelStudio.Studio;

/// <summary>What the door /api/worker/v1 does (PIPELINE "The worker"). Each runs only behind the door's check of the worker's key.</summary>
internal static class WorkerRules
{
    public const int LeaseSeconds = 300, MostTakes = 10, MostFailures = 3;

    public static readonly Error Gone = new((ErrorKind)410, "task.gone", "The task is not wanted any more.");

    /// <summary>The task of this lease, while the lease holds; it is locked until the transaction ends.</summary>
    public static async Task<HeldTask?> HeldAsync(SqlTx tx, Guid lease, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await tx.QueryAsync("""
            select id, kind, story_id, chapter_id, hashes, meta::text from worker_tasks where lease = $1 and state = 'leased' and lease_until > $2
            """, static r => new HeldTask(r.GetGuid(0), r.GetString(1), r.GetGuid(2), r.GetGuid(3), r.GetFieldValue<string[]>(4), r.GetString(5)), ct, lease, now);
        return rows.Count == 1 ? rows[0] : null;
    }

    /// <summary>Holds the story of a task's lease, in the order every change takes its locks, then reads the task.</summary>
    public static async Task<HeldTask?> LockHeldAsync(SqlTx tx, Guid lease, DateTimeOffset now, CancellationToken ct)
    {
        var story = await tx.QueryAsync("select story_id from worker_tasks where lease = $1", static r => r.GetGuid(0), ct, lease);
        if (story.Count == 0 || !await StudioStore.LockAsync(tx, story[0], ct)) return null;
        return await HeldAsync(tx, lease, now, ct);
    }
}

/// <param name="App">The connected program the door let in, never taken from the body.</param>
public sealed record TakeRequest(string[]? Kinds, string? Worker, Guid App = default);

/// <param name="Id">The lease: the calls about the task name it.</param>
public sealed record TakenTask(Guid Id, string Kind, int Lease, JsonElement Input);

/// <summary>Gives out the next task: what a person moved to the front first, then all clips, then speaking, then mixing, the oldest chapter first. A task whose lease ran out is given out again. Null: nothing to do.</summary>
public sealed class TakeTask(NpgsqlDataSource db, TimeProvider clock, ChapterNews news, LiveHub live) : Service<TakeRequest, TakenTask?>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override Error? Validate(TakeRequest input) =>
        input.Kinds is { Length: > 0 and <= 10 } kinds && kinds.All(k => Words.TaskKinds.Contains(k)) && (input.Worker?.Length ?? 0) <= 100 ? null : Error.Invalid("invalid", "The kinds are translate, clip, speak and mix.");

    protected override async ValueTask<Result<TakenTask?>> Run(Call<TakeRequest> c)
    {
        await using var tx = await SqlTx.BeginAsync(db, c.Ct);
        var now = clock.GetUtcNow();
        // a task that was lost again and again (a worker that dies on it) is given up
        var given = await tx.QueryAsync("update worker_tasks set state = 'failed', error = 'lost', lease = null where state = 'leased' and lease_until <= $1 and takes >= $2 returning story_id, kind, chapter_id",
            static r => (Story: r.GetGuid(0), Kind: r.GetString(1), Chapter: r.GetGuid(2)), c.Ct, now, WorkerRules.MostTakes);
        foreach (var task in given.Where(t => t.Kind == Words.Translate)) await PcTranslation.FailAsync(tx, task.Chapter, c.Ct);
        var lost = given.Select(t => t.Story).ToList();
        foreach (var story in lost.Distinct()) await Planner.AdvanceAsync(tx, story, c.Ct);
        var lease = Ids.New();
        var taken = await tx.QueryAsync($"""
            update worker_tasks set state = 'leased', lease = $1, lease_until = $2, worker = $3, takes = takes + 1, app_id = $6
            where id = (
              select t.id from worker_tasks t join chapters c on c.id = t.chapter_id
              where t.kind = any($4) and (t.state = 'waiting' or (t.state = 'leased' and t.lease_until <= $5))
              order by {Speaking.Order("t", "c")} limit 1 for update of t skip locked)
            returning kind, input::text, story_id
            """, static r => (Kind: r.GetString(0), Input: r.GetString(1), Story: r.GetGuid(2)), c.Ct, lease, now.AddSeconds(WorkerRules.LeaseSeconds), c.In.Worker ?? "", c.In.Kinds!, now, c.In.App);
        await tx.CommitAsync(c.Ct);
        foreach (var story in lost.Distinct()) await news.TellAsync(story, c.Ct);
        if (taken.Count == 0) return (TakenTask?)null;
        // the page of the speaking program shows which chapter it is and how far
        live.PublishRegion(Speakers.Topic, Speakers.Region);
        // the page of a chapter the PC translates says from here on that it does
        if (taken[0].Kind == Words.Translate) await news.TellAsync(taken[0].Story, c.Ct);
        using var input = JsonDocument.Parse(taken[0].Input);
        return new TakenTask(lease, taken[0].Kind, WorkerRules.LeaseSeconds, input.RootElement.Clone());
    }
}

/// <summary>The worker is still at it: the lease starts again. 410: the task is not wanted any more.</summary>
public sealed class KeepTask(NpgsqlDataSource db, TimeProvider clock) : Service<Guid, None>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var now = clock.GetUtcNow();
        var kept = await db.ExecAsync("update worker_tasks set lease_until = $2 where lease = $1 and state = 'leased' and lease_until > $3", c.Ct, c.In, now.AddSeconds(WorkerRules.LeaseSeconds), now);
        return kept == 1 ? default(None) : WorkerRules.Gone;
    }
}

public sealed record TaskFile(Guid Task, string Name, string? ContentType, long? Length, Stream Body);

/// <summary>One file of a result: its name and type are checked, it is written as <c>.partial</c> and then renamed.</summary>
public sealed class PutTaskFile(NpgsqlDataSource db, TimeProvider clock, StudioFiles files) : Service<TaskFile, None>
{
    public const long MostMixBytes = 200_000_000, MostSoundBytes = 20_000_000;

    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    private static readonly Error TooLarge = new(ErrorKind.TooLarge, "too_large", "The file is too large.");

    protected override Error? Validate(TaskFile input) => StudioFiles.IsName(input.Name) ? null : Error.Invalid("task.name", "The name is a-z, 0-9 and dash, at most 60 characters.");

    private async Task<HeldTask?> HeldAsync(Guid lease, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        return await WorkerRules.HeldAsync(tx, lease, clock.GetUtcNow(), ct);
    }

    protected override async ValueTask<Result<None>> Run(Call<TaskFile> c)
    {
        if (await HeldAsync(c.In.Task, c.Ct) is not { } task) return WorkerRules.Gone;
        var mix = task.Kind == Words.Mix;
        if (!string.Equals(c.In.ContentType, mix ? "audio/mp4" : "audio/flac", StringComparison.OrdinalIgnoreCase)) return Error.Invalid("task.type", "The type of the file does not fit the task.");
        var most = mix ? MostMixBytes : MostSoundBytes;
        if (c.In.Length > most) return TooLarge;

        var path = files.TaskFile(task.Id, c.In.Name);
        var partial = path + ".partial";
        Directory.CreateDirectory(files.Task(task.Id));
        var done = false;
        try
        {
            await using (var into = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[64 * 1024];
                var head = new byte[8];
                long total = 0;
                int read;
                while ((read = await c.In.Body.ReadAsync(buffer, c.Ct)) > 0)
                {
                    if (total < head.Length) buffer.AsSpan(0, (int)Math.Min(read, head.Length - total)).CopyTo(head.AsSpan((int)total));
                    if ((total += read) > most) return TooLarge;
                    await into.WriteAsync(buffer.AsMemory(0, read), c.Ct);
                }
                // the first bytes say what it is (FILE-02)
                var fits = mix ? total >= 8 && head.AsSpan(4, 4).SequenceEqual("ftyp"u8) : total >= 4 && head.AsSpan(0, 4).SequenceEqual("fLaC"u8);
                if (!fits) return Error.Invalid("task.type", "The file is not of the type the task asks for.");
            }
            // the lease may have ended while the file came in
            if (await HeldAsync(c.In.Task, c.Ct) is null) return WorkerRules.Gone;
            File.Move(partial, path, overwrite: true);
            done = true;
            return default(None);
        }
        finally
        {
            if (!done) File.Delete(partial);
        }
    }
}

public sealed record DoneRequest(Guid Task, JsonElement Output);

/// <summary>The task is done: the output is stored and the chapter goes on.</summary>
public sealed class FinishTask(NpgsqlDataSource db, TimeProvider clock, StudioFiles files, ChapterNews news, Jobs jobs) : Service<DoneRequest, None>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override Error? Validate(DoneRequest input) => input.Output.ValueKind == JsonValueKind.Object ? null : Error.Invalid("task.output", "The output is missing.");

    protected override async ValueTask<Result<None>> Run(Call<DoneRequest> c)
    {
        await using var tx = await SqlTx.BeginAsync(db, c.Ct);
        if (await WorkerRules.LockHeldAsync(tx, c.In.Task, clock.GetUtcNow(), c.Ct) is not { } task) return WorkerRules.Gone;
        var stored = task.Kind == Words.Translate
            ? await PcTranslation.StoreAsync(tx, jobs, task, c.In.Output, c.Ct)
            : await TaskResults.StoreAsync(tx, files, task, c.In.Output, c.Ct);
        if (!stored.Ok) return stored.Error!;
        await tx.ExecAsync("delete from worker_tasks where id = $1", c.Ct, task.Id);
        // a clip is the story's: every chapter of it may go on
        await Planner.AdvanceAsync(tx, task.Story, c.Ct, task.Kind == Words.Clip ? null : task.Chapter);
        // a chapter in front that is done stands in its normal place again when something in it is changed
        await tx.ExecAsync("update chapters set front = null where story_id = $1 and front is not null and state = 'done'", c.Ct, task.Story);
        await tx.CommitAsync(c.Ct);
        files.DropTask(task.Id);
        await news.TellAsync(task.Story, c.Ct);
        return default(None);
    }
}

public sealed record FailedRequest(Guid Task, string? Code, string? Message);

/// <summary>The worker could not do it: tried again, given up after three times. The message is kept short and never logged.</summary>
public sealed class FailTask(NpgsqlDataSource db, TimeProvider clock, ChapterNews news) : Service<FailedRequest, None>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override async ValueTask<Result<None>> Run(Call<FailedRequest> c)
    {
        await using var tx = await SqlTx.BeginAsync(db, c.Ct);
        if (await WorkerRules.LockHeldAsync(tx, c.In.Task, clock.GetUtcNow(), c.Ct) is not { } task) return WorkerRules.Gone;
        var code = new string([.. (c.In.Code ?? "").Where(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' or '.').Take(40)]);
        var state = await tx.QueryAsync("""
            update worker_tasks set failures = failures + 1, state = case when failures + 1 >= $2 then 'failed' else 'waiting' end, takes = 0, lease = null, lease_until = null, error = $3 where id = $1 returning state
            """, static r => r.GetString(0), c.Ct, task.Id, WorkerRules.MostFailures, code.Length == 0 ? "worker" : code);
        if (task.Kind == Words.Translate && state[0] == "failed") await PcTranslation.FailAsync(tx, task.Chapter, c.Ct);
        await Planner.AdvanceAsync(tx, task.Story, c.Ct, task.Kind == Words.Clip ? null : task.Chapter);
        await tx.CommitAsync(c.Ct);
        await news.TellAsync(task.Story, c.Ct);
        return default(None);
    }
}

/// <summary>A clip a line is spoken with, or a sound the mix joins, by its hash.</summary>
public sealed class ReadWorkerSound(NpgsqlDataSource db, StudioFiles files) : Service<string, SoundFile>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override async ValueTask<Result<SoundFile>> Run(Call<string> c)
    {
        if (!StudioFiles.IsHash(c.In)) return Error.NotFound();
        var story = await db.ScalarAsync<Guid?>("select story_id from sounds where hash = $1 limit 1", c.Ct, c.In);
        return story is { } s ? Sounds.Of(files.Sound(s, c.In), "audio/flac") : Error.NotFound();
    }
}
