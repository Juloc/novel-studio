using Base.Data;
using Npgsql;

namespace NovelStudio.Studio;

/// <summary>
/// The files follow the rows: a story that is gone (its person was deleted) takes its folder along, and what a worker sent for a task that is no more is removed. Looks once an hour.
/// </summary>
public sealed class StudioSweep(NpgsqlDataSource db, StudioFiles files, ILogger<StudioSweep> log) : BackgroundService
{
    public async Task SweepAsync(CancellationToken ct)
    {
        if (!Directory.Exists(files.Root)) return;
        foreach (var folder in Directory.GetDirectories(files.Root))
        {
            if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out var story)) continue;
            if (await db.ScalarAsync<int?>("select 1 from stories where id = $1", ct, story) is null) Directory.Delete(folder, recursive: true);
        }
        if (!Directory.Exists(files.Tasks)) return;
        foreach (var folder in Directory.GetDirectories(files.Tasks))
            if (Guid.TryParseExact(Path.GetFileName(folder), "N", out var task) && await db.ScalarAsync<int?>("select 1 from worker_tasks where id = $1", ct, task) is null)
                Directory.Delete(folder, recursive: true);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                try { await SweepAsync(stoppingToken); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning("The sound files could not be swept ({Type}).", e.GetType().Name); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
