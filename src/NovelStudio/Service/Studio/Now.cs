using System.Text.Json.Serialization;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web;
using Npgsql;

namespace NovelStudio.Studio;

/// <summary>How many figures of a chapter there are (<paramref name="Total"/>) and how many have their voice.</summary>
public sealed record VoiceCount(int Done, int Total);

/// <param name="Done">Sentences that have their sound, of <paramref name="Total"/>; while the step is <c>translating</c> translated lines of all lines.</param>
/// <param name="Id">Null for another person's chapter, like every name and text of it.</param>
/// <param name="Own">The chapter belongs to the person who connected this program.</param>
/// <param name="Step"><c>translating</c>, <c>voices</c>, <c>speaking</c> or <c>mixing</c>.</param>
/// <param name="Figure">Who speaks the first line of the task; null for the narrator and outside speaking.</param>
/// <param name="Number">The number of that sentence.</param>
/// <param name="Left">Seconds; null while the pace is not known.</param>
/// <param name="Translation">The PC translates or translated this chapter: the program shows the step.</param>
public sealed record SpokenNow(string Novel, string Chapter, int Done, int Total, Guid? Id, bool Own, string Step, VoiceCount Voices, string? Figure, string? Text, int? Number, long? Left, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Translation = false);

/// <param name="Step"><c>translating</c> while it waits for its translation: then the numbers count lines.</param>
public sealed record SpokenNext(string Novel, string Chapter, int Total, Guid? Id, bool Own, int Done, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Step = null);

/// <summary>What <c>GET /now</c> answers (docs/PROGRAM.md).</summary>
public sealed record NowView(SpokenNow? Current, IReadOnlyList<SpokenNext> Next);

/// <summary>
/// What the program shows: the chapter of the task it holds and at most <see cref="Most"/> chapters that wait next, in the order they are given out. A task another program holds is that program's and is not shown.
/// Names and texts only of chapters of the person who connected this program (DATA-03); those of other people count without them.
/// </summary>
public sealed class ReadNow(NpgsqlDataSource db, TimeProvider clock) : Service<Guid, NowView>
{
    public const int Most = 8;

    private const int MostText = 300;

    public override ServiceInfo Info => ServiceInfo.Door(Op.Read);

    private sealed record Held(Guid Id, Guid Story, bool Own, string Novel, string Title, string Kind, string? Line, int Done, int Total, bool ByPc);

    protected override async ValueTask<Result<NowView>> Run(Call<Guid> c)
    {
        var now = clock.GetUtcNow();
        var held = await db.QueryAsync($"""
            select w.id, w.story_id, coalesce(a.granted_by = w.user_id, false), w.novel, w.title, w.kind, w.input->'lines'->0->>'id', n.done, n.total, w.by_pc
            from connected_apps a cross join lateral {Speaking.Current("a.id", "$2")} w cross join lateral {Speaking.Count("w")} n where a.id = $1
            """, static r => new Held(r.GetGuid(0), r.GetGuid(1), r.GetBoolean(2), r.GetString(3), r.GetString(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6), r.GetInt32(7), r.GetInt32(8), r.GetBoolean(9)), c.Ct, c.In, now);
        var current = held.Count == 0 ? null : await DetailAsync(held[0], c.Ct);
        // waiting, or held by a lease that ran out: any program may take it
        var next = await db.QueryAsync($"""
            select s.title, c.title, n.total, c.id, coalesce(a.granted_by = s.user_id, false), n.done, n.translating
            from (select t.chapter_id, min(array[-coalesce(o.front, 0), {Speaking.Kind("t")}]) as first from worker_tasks t join chapters o on o.id = t.chapter_id
                  where (t.state = 'waiting' or (t.state = 'leased' and t.lease_until <= $1)) and t.chapter_id is distinct from $2 group by t.chapter_id) w
            join chapters c on c.id = w.chapter_id join stories s on s.id = c.story_id join connected_apps a on a.id = $3 cross join lateral {Speaking.Count("c")} n
            order by w.first, c.created_at, c.id limit {Most}
            """, static r =>
        {
            var own = r.GetBoolean(4);
            return new SpokenNext(own ? r.GetString(0) : "", own ? r.GetString(1) : "", r.GetInt32(2), own ? r.GetGuid(3) : null, own, r.GetInt32(5), r.GetBoolean(6) ? "translating" : null);
        }, c.Ct, now, held.Count == 0 ? Guid.Empty : held[0].Id, c.In);
        return new NowView(current, next.ToList());
    }

    private async Task<SpokenNow> DetailAsync(Held w, CancellationToken ct)
    {
        var voices = (await db.QueryAsync("""
            select count(*) filter (where f.seed is not null and not exists (select 1 from worker_tasks k where k.story_id = f.story_id and k.kind = 'clip' and k.state <> 'failed' and k.meta->>'figure' = f.id::text))::int, count(*)::int
            from figures f where f.story_id = $1 and exists (select 1 from pieces p where p.chapter_id = $2 and (p.figure_id = f.id or (p.figure_id is null and f.number = 0)))
            """, static r => new VoiceCount(r.GetInt32(0), r.GetInt32(1)), ct, w.Story, w.Id))[0];
        var step = w.Kind switch { Words.Translate => "translating", Words.Clip => "voices", Words.Speak => "speaking", _ => "mixing" };

        string? figure = null, text = null;
        int? number = null;
        if (w.Own && w.Kind == Words.Speak && Guid.TryParse(w.Line, out var line))
        {
            var said = await db.QueryAsync("select p.number, p.body, f.name, coalesce(f.number, 0) from pieces p left join figures f on f.id = p.figure_id where p.id = $1 and p.chapter_id = $2",
                static r => (Number: r.GetInt32(0), Body: r.GetString(1), Figure: r.GetInt32(3) == 0 ? null : r.GetString(2)), ct, line, w.Id);
            if (said.Count == 1)
            {
                (number, figure) = (said[0].Number, said[0].Figure);
                text = said[0].Body.Length > MostText ? said[0].Body[..(MostText - 1)] + "…" : said[0].Body;
            }
        }

        long? left = null;
        if (w.Kind == Words.Speak)
        {
            var made = await db.QueryAsync("select x.created_at from pieces q join sounds x on x.story_id = $1 and x.hash = q.sound where q.chapter_id = $2 order by x.created_at desc limit 100",
                static r => r.GetFieldValue<DateTimeOffset>(0), ct, w.Story, w.Id);
            left = Speaking.Left(made, w.Total - w.Done);
        }
        return new SpokenNow(w.Own ? w.Novel : "", w.Own ? w.Title : "", w.Done, w.Total, w.Own ? w.Id : null, w.Own, step, voices, figure, text, number, left, w.ByPc);
    }
}

/// <param name="App">The connected program the door let in, never taken from the body.</param>
public sealed record FirstRequest(Guid? Chapter, Guid App = default);

/// <summary>
/// "Speak this now": puts a chapter of the person who connected the program first. The chapter that was interrupted comes right after it; a running task ends normally and nothing is made again.
/// 404 for a chapter that is not that person's.
/// </summary>
public sealed class MoveFirst(NpgsqlDataSource db, TimeProvider clock, LiveHub live) : Service<FirstRequest, None>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override Error? Validate(FirstRequest input) => input.Chapter is null ? Error.Invalid("invalid", "The chapter is missing.") : null;

    protected override async ValueTask<Result<None>> Run(Call<FirstRequest> c)
    {
        var chapter = c.In.Chapter!.Value;
        var now = clock.GetUtcNow();
        await using var tx = await SqlTx.BeginAsync(db, c.Ct);
        // one move at a time: each takes the numbers above the highest
        await tx.ExecAsync("select pg_advisory_xact_lock(hashtext('novel.front'))", c.Ct);
        var own = await tx.QueryAsync("select c.state from chapters c join stories s on s.id = c.story_id join connected_apps a on a.granted_by = s.user_id where c.id = $1 and a.id = $2",
            static r => r.GetString(0), c.Ct, chapter, c.In.App);
        if (own.Count == 0) return Error.NotFound();
        if (own[0] == Words.Done) return default(None);

        // the chapter this program speaks now; between two tasks the one that would have come next
        var spoken = await tx.QueryAsync($"select w.id from {Speaking.Current("$1", "$2")} w", static r => r.GetGuid(0), c.Ct, c.In.App, now);
        if (spoken.Count == 0)
            spoken = await tx.QueryAsync($"""
                select t.chapter_id from worker_tasks t join chapters c on c.id = t.chapter_id where t.state = 'waiting' or (t.state = 'leased' and t.lease_until <= $1)
                order by {Speaking.Order("t", "c")} limit 1
                """, static r => r.GetGuid(0), c.Ct, now);
        var interrupted = spoken.Count == 1 && spoken[0] != chapter ? spoken[0] : (Guid?)null;
        await tx.ExecAsync("""
            update chapters set front = (select coalesce(max(front), 0) from chapters) + case when id = $1 then 2 else 1 end where id = $1 or id = $2
            """, c.Ct, chapter, interrupted ?? chapter);
        await tx.CommitAsync(c.Ct);
        live.PublishRegion(Speakers.Topic, Speakers.Region);
        return default(None);
    }
}
