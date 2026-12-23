using Base.Core;
using Base.Service;

namespace NovelStudio.Studio;

/// <summary>Makes the key of the worker, in place of the one before; the answer is the only time it is shown.</summary>
[NoTool("has a step-up")]
public sealed class MakeWorkerKey : Service<None, string>
{
    public const string Purpose = "novel.worker_key";

    public override ServiceInfo Info => new(Op.Write, Words.WorkerPermission, Area.Admin) { StepUp = Purpose, Secret = true };

    protected override async ValueTask<Result<string>> Run(Call<None> c)
    {
        var key = WorkerKeys.NewKey();
        await c.Tx.ExecAsync("update worker_keys set revoked_at = now() where revoked_at is null", c.Ct);
        await c.Tx.ExecAsync("insert into worker_keys (id, hash, created_by) values ($1, $2, $3)", c.Ct, Ids.New(), WorkerKeys.Hash(key), c.UserId);
        return key;
    }
}

/// <summary>Takes the worker's key back: the door answers no one until a new one is made.</summary>
[NoTool("has a step-up")]
public sealed class RevokeWorkerKey : Service<None, None>
{
    public override ServiceInfo Info => new(Op.Write, Words.WorkerPermission, Area.Admin) { StepUp = MakeWorkerKey.Purpose };

    protected override async ValueTask<Result<None>> Run(Call<None> c)
    {
        await c.Tx.ExecAsync("update worker_keys set revoked_at = now() where revoked_at is null", c.Ct);
        return default(None);
    }
}

/// <summary>When the key that works now was made and when the worker last asked; both null while there is none.</summary>
public sealed record WorkerKeyState(DateTimeOffset? Made, DateTimeOffset? Seen, bool Lately);

[NoTool("the key is the administrator's")]
public sealed class ReadWorkerKey(TimeProvider clock) : Service<None, WorkerKeyState>
{
    public override ServiceInfo Info => new(Op.Read, Words.WorkerPermission, Area.Admin);

    protected override async ValueTask<Result<WorkerKeyState>> Run(Call<None> c)
    {
        var rows = await c.Sql.QueryAsync("select created_at, seen_at from worker_keys where revoked_at is null order by created_at desc limit 1",
            static r => (Made: r.GetFieldValue<DateTimeOffset>(0), Seen: r.IsDBNull(1) ? (DateTimeOffset?)null : r.GetFieldValue<DateTimeOffset>(1)), c.Ct);
        if (rows.Count == 0) return new WorkerKeyState(null, null, false);
        return new WorkerKeyState(rows[0].Made, rows[0].Seen, rows[0].Seen > clock.GetUtcNow() - ReadChapter.Lately);
    }
}
