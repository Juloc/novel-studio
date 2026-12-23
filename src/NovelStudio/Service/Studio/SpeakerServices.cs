using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web;
using Npgsql;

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

/// <summary>What a program sends to <c>POST /state</c> (docs/PROGRAM.md); <see cref="App"/> is the connected app the door let in, never taken from the body.</summary>
public sealed record SpeakerReport(string? Name, string? Version, string? Phase, string? Step = null, long? Done = null, long? Total = null, string? Code = null, Guid App = default);

/// <summary>Keeps what the program says now. A step and the bytes count only during the setup, a code only with a problem; what does not belong to the phase is not kept.</summary>
public sealed class PutSpeakerState(NpgsqlDataSource db, TimeProvider clock, LiveHub live) : Service<SpeakerReport, None>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override Error? Validate(SpeakerReport r) =>
        Text(r.Name, Speakers.MostName) && Text(r.Version, Speakers.MostVersion)
        && r.Phase is { } phase && Speakers.Phases.Contains(phase)
        && (r.Step is null || Speakers.Steps.Contains(r.Step))
        && (r.Code is null || Speakers.Codes.Contains(r.Code))
        && r.Done is null or >= 0 && r.Total is null or >= 0
            ? null : Error.Invalid("invalid", "A field of the state is missing or has a value the app does not know.");

    private static bool Text(string? value, int most) => !string.IsNullOrWhiteSpace(value) && value.Length <= most && !value.Any(char.IsControl);

    protected override async ValueTask<Result<None>> Run(Call<SpeakerReport> c)
    {
        var (r, setup) = (c.In, c.In.Phase == Speakers.Setup);
        await db.ExecAsync("""
            insert into speaking_programs (app_id, name, version, phase, step, done, total, code, seen_at) values ($1, $2, $3, $4, $5, $6, $7, $8, $9)
            on conflict (app_id) do update set name = excluded.name, version = excluded.version, phase = excluded.phase, step = excluded.step, done = excluded.done, total = excluded.total, code = excluded.code, seen_at = excluded.seen_at
            """, c.Ct, r.App, r.Name, r.Version, r.Phase, setup ? r.Step : null, setup ? r.Done : null, setup ? r.Total : null, r.Phase == Speakers.Problem ? r.Code : null, clock.GetUtcNow());
        live.PublishRegion(Speakers.Topic, Speakers.Region);
        return default(None);
    }
}

/// <summary>The program this build carries; 404 <c>no_program</c> when it has none.</summary>
[NoTool("a file for the administrator's browser")]
public sealed class ReadProgramDownload(SpeakerProgram program) : Service<None, ProgramData>
{
    public override ServiceInfo Info => new(Op.Read, Words.WorkerPermission, Area.Admin);

    protected override async ValueTask<Result<ProgramData>> Run(Call<None> c) =>
        await program.ReadAsync(c.Ct) is { } data ? data : Error.NotFound("no_program", "This build of the app carries no program.");
}
