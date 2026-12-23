using Base.Core;
using Base.Data;
using Base.Web;
using Npgsql;

namespace NovelStudio.Studio;

/// <summary>Step 1: the chapter is cut into pieces, and the order of the AI for the chapter is started (PIPELINE "1. Split").</summary>
public sealed class SplitJob(NpgsqlDataSource db, IChapterAi ai, ChapterNews news, Jobs jobs, TimeProvider clock, ILogger<SplitJob> log) : ChapterJob(db, ai, news, log)
{
    public const string Name = "novel.split";

    public override string Kind => Name;

    public const int PiecesPerCall = 60, CharsPerFiguresCall = 150_000;

    protected override async Task RunAsync(Chapter chapter, CancellationToken ct)
    {
        await InTxAsync(async tx =>
        {
            if (!await StudioStore.LockAsync(tx, chapter.Story, ct)) return;
            var made = (await tx.QueryAsync("select 1 from pieces where chapter_id = $1 limit 1", static r => 1, ct, chapter.Id)).Count > 0;
            if (!made)
            {
                var pieces = Splitter.Split(chapter.Body);
                await tx.ExecAsync("""
                    insert into pieces (id, chapter_id, number, kind, start, length, paragraph, break_after, body, split_unsure)
                    select * from unnest($1::uuid[], array_fill($2::uuid, array[$3]), $4::int[], $5::text[], $6::int[], $7::int[], $8::int[], $9::boolean[], $10::text[], $11::boolean[])
                    """, ct, pieces.Select(_ => Ids.New()).ToArray(), chapter.Id, pieces.Count, pieces.Select(p => p.Number).ToArray(), pieces.Select(p => p.Kind).ToArray(),
                    pieces.Select(p => p.Start).ToArray(), pieces.Select(p => p.Length).ToArray(), pieces.Select(p => p.Paragraph).ToArray(), pieces.Select(p => p.BreakAfter).ToArray(),
                    pieces.Select(p => p.Text).ToArray(), pieces.Select(p => p.Unsure).ToArray());

                var spoken = pieces.Count(p => p.Kind != Words.Narration);
                var calls = 2 + 3 * Batches(spoken) + Batches(chapter.Body.Length, CharsPerFiguresCall) - 1;
                var order = await Ai.StartAsync(tx, chapter.Person, calls, ct);
                if (order.Ok) await tx.ExecAsync("update chapters set order_id = $2 where id = $1", ct, chapter.Id, order.Value);
                // one order per person at a time: the next chapter waits for it instead of going without the AI
                else if (order.Error!.Code == AiCodes.OrderRunning) throw new JobLaterException(clock.GetUtcNow() + TimeSpan.FromMinutes(1));
                else await tx.ExecAsync("update chapters set ai = 'off', ai_note = $2 where id = $1", ct, chapter.Id, order.Error.Code);
                await tx.ExecAsync("update chapters set state = 'figures' where id = $1", ct, chapter.Id);
            }
            await jobs.QueueAsync(tx, FiguresJob.Name, chapter.Id.ToString("N"), ct: ct);
        }, ct);
    }

    public static int Batches(int count, int per = PiecesPerCall) => (count + per - 1) / per;
}
