using Base.Core;
using Base.Data;
using Base.Service;

namespace NovelStudio.Studio;

/// <summary>A connected program on a PC and what it last said; <see cref="Seen"/> is null while it has not asked yet, the rest of its report while it has not sent one.</summary>
public sealed record SpeakingProgram(Guid App, string Name, string? Phase, string? Step, long? Done, long? Total, string? Code, DateTimeOffset? Seen, bool Lately);

[NoTool("the program on the PC is the administrator's")]
public sealed class ReadSpeakers(TimeProvider clock) : Service<None, IReadOnlyList<SpeakingProgram>>
{
    public override ServiceInfo Info => new(Op.Read, Words.WorkerPermission, Area.Admin);

    protected override async ValueTask<Result<IReadOnlyList<SpeakingProgram>>> Run(Call<None> c)
    {
        var since = clock.GetUtcNow() - ReadChapter.Lately;
        var rows = await c.Sql.QueryAsync("""
            select a.id, coalesce(p.name, a.name), p.phase, p.step, p.done, p.total, p.code, p.seen_at
            from connected_apps a left join speaking_programs p on p.app_id = a.id
            where a.revoked_at is null and $1 = any(a.scopes) order by a.linked_at limit 50
            """, r => new SpeakingProgram(r.GetGuid(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetInt64(4),
                r.IsDBNull(5) ? null : r.GetInt64(5), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetFieldValue<DateTimeOffset>(7), !r.IsDBNull(7) && r.GetFieldValue<DateTimeOffset>(7) > since),
            c.Ct, Speakers.Scope);
        return rows.ToList();
    }
}
