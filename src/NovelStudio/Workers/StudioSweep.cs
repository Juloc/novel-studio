using Base.Data;
using Npgsql;

namespace NovelStudio.Studio;

/// <summary>
/// Once an hour and at the start: the older chapters get their list of figures, and the files follow the rows: a story that is gone (its person was deleted) takes its folder along, and what a worker sent for a task that is no more is removed.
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

    /// <summary>
    /// The chapters from before the figures were listed get their list once, so that their page shows the card too (PIPELINE "2a. Check the figures"): nothing is new and nothing waits.
    /// One chapter at a time; one that fails is logged (without its title) and tried again at the next look.
    /// </summary>
    public async Task ListOldAsync(CancellationToken ct)
    {
        var chapters = await db.QueryAsync("select id, story_id from chapters where figures_done and not figures_listed order by id",
            static r => (Id: r.GetGuid(0), Story: r.GetGuid(1)), ct);
        foreach (var chapter in chapters)
        {
            try
            {
                await using var tx = await SqlTx.BeginAsync(db, ct);
                if (!await StudioStore.LockAsync(tx, chapter.Story, ct)) continue;
                // asked again under the lock: the chapter may have been deleted or started again
                if (await tx.ExecAsync("update chapters set figures_listed = true where id = $1 and figures_done and not figures_listed", ct, chapter.Id) == 1)
                    await ChapterFigureStore.ListAsync(tx, chapter.Story, chapter.Id, ct);
                await tx.CommitAsync(ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                log.LogWarning("The figures of chapter {Chapter} could not be listed ({Type}).", chapter.Id, e.GetType().Name);
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                try { await ListOldAsync(stoppingToken); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning("The figures of older chapters could not be listed ({Type}).", e.GetType().Name); }
                try { await SweepAsync(stoppingToken); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning("The sound files could not be swept ({Type}).", e.GetType().Name); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
