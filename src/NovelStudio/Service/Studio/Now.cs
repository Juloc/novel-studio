using Base.Core;
using Base.Data;
using Base.Service;
using Npgsql;

namespace NovelStudio.Studio;

/// <param name="Done">Sentences that have their sound, of <paramref name="Total"/>.</param>
public sealed record SpokenNow(string Novel, string Chapter, int Done, int Total);

public sealed record SpokenNext(string Novel, string Chapter, int Total);

/// <summary>What <c>GET /now</c> answers (docs/PROGRAM.md).</summary>
public sealed record NowView(SpokenNow? Current, IReadOnlyList<SpokenNext> Next);

/// <summary>
/// What the window of the program shows: the chapter of the task this program holds and at most <see cref="Most"/> chapters that wait next, in the order they are given out. A task another program holds is that program's and is not shown.
/// </summary>
public sealed class ReadNow(NpgsqlDataSource db, TimeProvider clock) : Service<Guid, NowView>
{
    public const int Most = 3;

    public override ServiceInfo Info => ServiceInfo.Door(Op.Read);

    protected override async ValueTask<Result<NowView>> Run(Call<Guid> c)
    {
        var now = clock.GetUtcNow();
        var current = await db.QueryAsync($"""
            select w.id, w.novel, w.title, n.done, n.total from {Speaking.Current("$1", "$2")} w cross join lateral {Speaking.Count("w")} n
            """, static r => (Id: r.GetGuid(0), Now: new SpokenNow(r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetInt32(4))), c.Ct, c.In, now);
        // waiting, or held by a lease that ran out: any program may take it
        var next = await db.QueryAsync($"""
            select s.title, c.title, (select count(q.id)::int from pieces q where q.chapter_id = c.id)
            from (select chapter_id, min(case kind when 'clip' then 0 when 'speak' then 1 else 2 end) as first from worker_tasks
                  where (state = 'waiting' or (state = 'leased' and lease_until <= $1)) and chapter_id is distinct from $2 group by chapter_id) w
            join chapters c on c.id = w.chapter_id join stories s on s.id = c.story_id
            order by w.first, c.created_at, c.id limit {Most}
            """, static r => new SpokenNext(r.GetString(0), r.GetString(1), r.GetInt32(2)), c.Ct, now, current.Count == 0 ? Guid.Empty : current[0].Id);
        return new NowView(current.Count == 0 ? null : current[0].Now, next.ToList());
    }
}
