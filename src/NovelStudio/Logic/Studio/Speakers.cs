using Base.Data;
using Npgsql;

namespace NovelStudio.Studio;

/// <summary>The right a connected program on a PC holds, and what the app remembers of it (docs/PROGRAM.md).</summary>
public static class Speakers
{
    /// <summary>The one right of the app (<c>BaseAppOptions.Connect</c>): read the texts and send their sound.</summary>
    public const string Scope = "speak";

    /// <summary>Remembers that the program asked, at most once a minute.</summary>
    public static Task SeenAsync(NpgsqlDataSource db, Guid app, DateTimeOffset now, CancellationToken ct) =>
        db.ExecAsync("insert into speaking_programs (app_id, seen_at) values ($1, $2) on conflict (app_id) do update set seen_at = excluded.seen_at where speaking_programs.seen_at < $3", ct, app, now, now.AddMinutes(-1));
}
