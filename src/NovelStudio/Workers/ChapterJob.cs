using Base.Core;
using Base.Data;
using Base.Web;
using Npgsql;

namespace NovelStudio.Studio;

/// <summary>What the three jobs of a chapter share. The key of each job is the chapter; a job may run twice, so each looks first at what is done.</summary>
public abstract class ChapterJob(NpgsqlDataSource db, IChapterAi ai, ChapterNews news, ILogger log) : IJobHandler
{
    public abstract string Kind { get; }

    public TimeSpan Lease => TimeSpan.FromHours(3);          // a long chapter is many calls of up to five minutes

    public int MaxTries => Jobs.DefaultMaxTries;

    protected NpgsqlDataSource Db => db;
    protected IChapterAi Ai => ai;

    /// <summary>The pages of the person ask again.</summary>
    protected Task TellAsync(Guid story, CancellationToken ct) => news.TellAsync(story, ct);

    protected sealed record Chapter(Guid Id, Guid Story, Guid Person, string Body, string Ai, Guid? Order, bool FiguresDone, bool Labelled, string Language);

    public async Task RunAsync(JobContext job, CancellationToken ct)
    {
        var id = Guid.Parse(job.Key);
        var chapter = await db.FirstAsync("""
            select c.id, c.story_id, s.user_id, c.body, c.ai, c.order_id, c.figures_done, c.labelled, s.language from chapters c join stories s on s.id = c.story_id where c.id = $1
            """, static r => new Chapter(r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetGuid(5), r.GetBoolean(6), r.GetBoolean(7), r.GetString(8)), ct, id);
        if (chapter is null) return;
        try
        {
            await RunAsync(chapter, ct);
            await news.TellAsync(chapter.Story, ct);
        }
        catch (Exception e) when (e is not (JobLaterException or OperationCanceledException) && job.Tries >= MaxTries)
        {
            // the last try: the chapter says so, and the order of the person is free again
            // read again: the job may have started an order of its own
            if (await db.ScalarAsync<Guid?>("select order_id from chapters where id = $1", ct, chapter.Id) is { } order) await ai.FinishAsync(order, ct);
            await db.ExecAsync("update chapters set state = 'failed', error = 'job' where id = $1", ct, chapter.Id);
            await news.TellAsync(chapter.Story, ct);
            log.LogWarning("A chapter job ({Kind}) gave up ({Type}).", Kind, e.GetType().Name);
            throw;
        }
    }

    protected abstract Task RunAsync(Chapter chapter, CancellationToken ct);

    /// <summary>The error that ends the AI for this chapter: the person's switch, a stopped order or one that is used up. Another error is a lost answer, nothing more.</summary>
    protected static bool Ends(Error error) => error.Code is AiCodes.Off or AiCodes.OrderStopped or AiCodes.OrderSpent;

    protected Task StopAiAsync(Guid chapter, string code, CancellationToken ct) =>
        db.ExecAsync("update chapters set ai = $2, ai_note = $3 where id = $1", ct, chapter, code == AiCodes.Off ? Words.AiOff : Words.AiStopped, code);

    protected async Task InTxAsync(Func<SqlTx, Task> work, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        await work(tx);
        await tx.CommitAsync(ct);
    }
}
