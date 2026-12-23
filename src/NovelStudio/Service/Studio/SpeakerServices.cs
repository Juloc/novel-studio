using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web;
using Npgsql;

namespace NovelStudio.Studio;

/// <summary>How far one part of the setup is, in bytes (for <c>install</c> in libraries).</summary>
public sealed record PartAmount(long? Done, long? Total);

/// <summary>The chapter a program speaks now; its name and address only for the person it belongs to (else null).</summary>
public sealed record SpokenChapter(Guid? Id, string? Title, string? Story, int Done, int Total, bool Translating = false);

/// <summary>A connected program on a PC and what it last said; <see cref="Seen"/> is null while it has not asked yet, the rest of its report while it has not sent one.</summary>
/// <param name="Parts">Done and total of libraries, install and models (six numbers); null outside the setup and from an older program.</param>
/// <param name="Speed">Bytes per second.</param>
/// <param name="Left">Seconds.</param>
public sealed record SpeakingProgram(Guid App, string Name, string? Phase, string? Step, long? Done, long? Total, string? Code, DateTimeOffset? Seen, bool Lately,
    long[]? Parts = null, int? Percent = null, long? Speed = null, long? Left = null, SpokenChapter? Current = null, bool HasChapters = false);

[NoTool("the program on the PC is the administrator's")]
public sealed class ReadSpeakers(TimeProvider clock) : Service<None, IReadOnlyList<SpeakingProgram>>
{
    public override ServiceInfo Info => new(Op.Read, Words.WorkerPermission, Area.Admin);

    protected override async ValueTask<Result<IReadOnlyList<SpeakingProgram>>> Run(Call<None> c)
    {
        var now = clock.GetUtcNow();
        var since = now - ReadChapter.Lately;
        var rows = await c.Sql.QueryAsync($"""
            select a.id, coalesce(p.name, a.name), p.phase, p.step, p.done, p.total, p.code, p.seen_at, p.parts, p.percent, p.speed, p.left_seconds,
              w.id is not null, case when w.user_id = $2 then w.id end, case when w.user_id = $2 then w.title end, case when w.user_id = $2 then w.novel end, coalesce(n.done, 0), coalesce(n.total, 0),
              exists (select 1 from chapters h join stories o on o.id = h.story_id where o.user_id = $2), coalesce(n.translating, false)
            from connected_apps a left join speaking_programs p on p.app_id = a.id
            left join lateral {Speaking.Current("a.id", "$3")} w on true left join lateral {Speaking.Count("w")} n on true
            where a.revoked_at is null and $1 = any(a.scopes) order by a.linked_at limit 50
            """, r => new SpeakingProgram(r.GetGuid(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetInt64(4),
                r.IsDBNull(5) ? null : r.GetInt64(5), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetFieldValue<DateTimeOffset>(7), !r.IsDBNull(7) && r.GetFieldValue<DateTimeOffset>(7) > since,
                r.IsDBNull(8) ? null : r.GetFieldValue<long[]>(8), r.IsDBNull(9) ? null : r.GetInt32(9), r.IsDBNull(10) ? null : r.GetInt64(10), r.IsDBNull(11) ? null : r.GetInt64(11),
                r.GetBoolean(12) ? new SpokenChapter(r.IsDBNull(13) ? null : r.GetGuid(13), r.IsDBNull(14) ? null : r.GetString(14), r.IsDBNull(15) ? null : r.GetString(15), r.GetInt32(16), r.GetInt32(17), r.GetBoolean(19)) : null,
                r.GetBoolean(18)),
            c.Ct, Speakers.Scope, c.UserId, now);
        return rows.ToList();
    }
}

/// <summary>What a program sends to <c>POST /state</c> (docs/PROGRAM.md); <see cref="App"/> is the connected app the door let in, never taken from the body.</summary>
public sealed record SpeakerReport(string? Name, string? Version, string? Phase, string? Step = null, long? Done = null, long? Total = null, string? Code = null,
    Dictionary<string, PartAmount?>? Parts = null, double? Percent = null, double? Speed = null, double? Left = null, Guid App = default);

/// <summary>Keeps what the program says now. A step, the bytes and the numbers of the setup count only during it, a code only with a problem; what does not belong to the phase is not kept.</summary>
public sealed class PutSpeakerState(NpgsqlDataSource db, TimeProvider clock, LiveHub live) : Service<SpeakerReport, None>
{
    public override ServiceInfo Info => ServiceInfo.Door(Op.Execute);

    protected override Error? Validate(SpeakerReport r) =>
        Text(r.Name, Speakers.MostName) && Text(r.Version, Speakers.MostVersion)
        && r.Phase is { } phase && Speakers.Phases.Contains(phase)
        && (r.Step is null || Speakers.Steps.Contains(r.Step))
        && (r.Code is null || Speakers.Codes.Contains(r.Code))
        && r.Done is null or >= 0 && r.Total is null or >= 0
        && (r.Parts is null || Known(r.Parts))
        && In(r.Percent, 100) && In(r.Speed, Speakers.MostSpeed) && In(r.Left, Speakers.MostLeft)
            ? null : Error.Invalid("invalid", "A field of the state is missing or has a value the app does not know.");

    private static bool Text(string? value, int most) => !string.IsNullOrWhiteSpace(value) && value.Length <= most && !value.Any(char.IsControl);

    private static bool In(double? value, double most) => value is not { } v || (double.IsFinite(v) && v >= 0 && v <= most);

    // all three parts and no other, each with 0 <= done <= total
    private static bool Known(Dictionary<string, PartAmount?> parts) =>
        parts.Count == Speakers.Parts.Length && Speakers.Parts.All(n => parts.GetValueOrDefault(n) is { Done: { } done, Total: { } total } && done >= 0 && done <= total && total <= Speakers.MostAmount);

    protected override async ValueTask<Result<None>> Run(Call<SpeakerReport> c)
    {
        // a pause in the middle of the setup keeps how far it is
        var (r, setup) = (c.In, c.In.Phase is Speakers.Setup or Speakers.Paused);
        var parts = setup && r.Parts is { } said ? Speakers.Parts.SelectMany(n => new[] { said[n]!.Done!.Value, said[n]!.Total!.Value }).ToArray() : null;
        await db.ExecAsync("""
            insert into speaking_programs (app_id, name, version, phase, step, done, total, code, seen_at, parts, percent, speed, left_seconds) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13)
            on conflict (app_id) do update set name = excluded.name, version = excluded.version, phase = excluded.phase, step = excluded.step, done = excluded.done, total = excluded.total, code = excluded.code, seen_at = excluded.seen_at,
              parts = excluded.parts, percent = excluded.percent, speed = excluded.speed, left_seconds = excluded.left_seconds
            """, c.Ct, r.App, r.Name, r.Version, r.Phase, setup ? r.Step : null, setup ? r.Done : null, setup ? r.Total : null, r.Phase == Speakers.Problem ? r.Code : null, clock.GetUtcNow(),
            parts, setup && r.Percent is { } percent ? (int)percent : null, setup && r.Speed is { } speed ? (long)speed : null, setup && r.Left is { } left ? (long)Math.Ceiling(left) : null);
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
