using Base.Data;
using Npgsql;

namespace NovelStudio.Studio;

/// <summary>The right a connected program on a PC holds, and what the app remembers of it (docs/PROGRAM.md).</summary>
public static class Speakers
{
    /// <summary>The one right of the app (<c>BaseAppOptions.Connect</c>): read the texts and send their sound.</summary>
    public const string Scope = "speak";

    /// <summary>The live topic of the installation's programs, and the name of the region of the page that asks again.</summary>
    public const string Topic = "speakers", Region = "speakers";

    public const string Setup = "setup", Ready = "ready", Working = "working", Waiting = "waiting", Paused = "paused", Problem = "problem";

    public static readonly string[] Phases = [Setup, Ready, Working, Waiting, Paused, Problem];
    public static readonly string[] Steps = ["python", "libraries", "models"];
    public static readonly string[] Codes = ["no_card", "disk_full", "download_failed", "install_failed", "worker_stopped"];

    public const int MostName = 100, MostVersion = 40;

    /// <summary>The parts of the setup, in the order the numbers are stored in.</summary>
    public static readonly string[] Parts = ["libraries", "install", "models"];

    /// <summary>Limits that only stop nonsense: 10 TB, 100 GB per second, 31 days.</summary>
    public const long MostAmount = 10_000_000_000_000, MostSpeed = 100_000_000_000, MostLeft = 31 * 24 * 3600;

    /// <summary>Remembers that the program asked, at most once a minute.</summary>
    public static Task SeenAsync(NpgsqlDataSource db, Guid app, DateTimeOffset now, CancellationToken ct) =>
        db.ExecAsync("insert into speaking_programs (app_id, seen_at) values ($1, $2) on conflict (app_id) do update set seen_at = excluded.seen_at where speaking_programs.seen_at < $3", ct, app, now, now.AddMinutes(-1));
}
