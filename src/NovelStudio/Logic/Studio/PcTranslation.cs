using System.Text.Json;
using Base.Core;
using Base.Data;
using Base.Web;

namespace NovelStudio.Studio;

/// <summary>
/// Step 0 done by the program on the person's PC (PIPELINE "0. Translate"): the lines go out as tasks of the kind <c>translate</c> in small batches, every answer is cleaned by code (<see cref="PcAnswers"/>)
/// and stored, and the last one ends the step as the AI's translation does. Every method runs in the caller's transaction; the story is locked before.
/// </summary>
public static class PcTranslation
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly Error Wrong = Error.Invalid("task.output", "The output does not fit the task.");

    /// <summary>A line of a task; the numbers 0 and -1 are the titles (<see cref="AiAnswers.ChapterTitle"/>, <see cref="AiAnswers.StoryTitle"/>).</summary>
    private sealed record TaskLine(int N, string Text);
    private sealed record TaskInput(string Source, string Target, List<TaskLine> Lines);
    private sealed record Output(List<TaskLine?>? Lines);

    private sealed record Row(string Body, string Language, string Translated, string Title, bool TitleFromText, string Story, bool StoryFromText, Guid StoryId);

    // the chapter while the PC translates it, locked; null when it does not any more
    private static async Task<Row?> ReadAsync(SqlTx tx, Guid chapter, CancellationToken ct)
    {
        var rows = await tx.QueryAsync($"""
            select c.body, s.language, c.translated::text, c.title, c.title_from_text, s.title, c.story_from_text, s.id from chapters c join stories s on s.id = c.story_id
            where c.id = $1 and c.state = '{Words.Translating}' and c.translate_by = '{Words.ByPc}' and c.source is null for update of c
            """, static r => new Row(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetBoolean(4), r.GetString(5), r.GetBoolean(6), r.GetGuid(7)), ct, chapter);
        return rows.Count == 1 ? rows[0] : null;
    }

    private static Dictionary<int, string> Done(string translated) => JsonSerializer.Deserialize<Dictionary<int, string>>(translated)!;

    /// <summary>Makes the tasks for what is still missing; with nothing missing the step ends. Runs again without making anything twice.</summary>
    public static async Task PlanAsync(SqlTx tx, Jobs jobs, Guid chapter, CancellationToken ct)
    {
        if (await ReadAsync(tx, chapter, ct) is not { } row) return;
        if ((await tx.QueryAsync("select 1 from worker_tasks where chapter_id = $1 and kind = 'translate' and state <> 'failed'", static r => 1, ct, chapter)).Count > 0) return;
        await tx.ExecAsync("delete from worker_tasks where chapter_id = $1 and kind = 'translate'", ct, chapter);
        var done = Done(row.Translated);
        var lines = TranslateJob.Lines(row.Body).Where(l => !done.ContainsKey(l.Number)).ToList();
        // a title that is still the heading of the text is translated like a line
        var heading = CreateChapter.HeadingOf(row.Body);
        if (heading is not null)
        {
            if (row.StoryFromText && row.Story == heading) lines.Insert(0, (AiAnswers.StoryTitle, heading));
            if (row.TitleFromText && row.Title == heading) lines.Insert(0, (AiAnswers.ChapterTitle, heading));
        }
        if (lines.Count == 0)
        {
            await CompleteAsync(tx, jobs, chapter, row.Body, done, ct);
            return;
        }
        var source = SourceLanguage.Of(row.Body) ?? "ja";
        foreach (var batch in PcAnswers.Batches(lines))
            await AddAsync(tx, row.StoryId, chapter, new TaskInput(source, row.Language, [.. batch.Select(l => new TaskLine(l.Number, l.Text))]), 0, ct);
    }

    private static Task AddAsync(SqlTx tx, Guid story, Guid chapter, TaskInput input, int failures, CancellationToken ct) =>
        tx.ExecAsync("insert into worker_tasks (id, kind, story_id, chapter_id, hashes, input, meta, failures) values ($1, 'translate', $2, $3, '{}', $4::jsonb, '{}', $5)", ct,
            Ids.New(), story, chapter, JsonSerializer.Serialize(input, Json), failures).AsTask();

    /// <summary>
    /// The answer to one task: what can be kept is stored; what is missing or cannot be kept is asked again in a task of its own, at most <see cref="WorkerRules.MostFailures"/> times; the last task ends the step.
    /// The caller deletes the answered task.
    /// </summary>
    internal static async Task<Result> StoreAsync(SqlTx tx, Jobs jobs, HeldTask task, JsonElement output, CancellationToken ct)
    {
        List<TaskLine?>? made;
        try { made = output.Deserialize<Output>(Json)?.Lines; }
        catch (JsonException) { return Wrong; }
        if (made is null || made.Any(l => l?.Text is null)) return Wrong;
        if (await ReadAsync(tx, task.Chapter, ct) is not { } row) return Result.Success;          // nobody wants it any more

        var (input, failures) = (await tx.QueryAsync("select input::text, failures from worker_tasks where id = $1",
            static r => (JsonSerializer.Deserialize<TaskInput>(r.GetString(0), Json)!, r.GetInt32(1)), ct, task.Id))[0];
        var answers = made.GroupBy(l => l!.N).ToDictionary(g => g.Key, g => g.First()!.Text);
        var fresh = new Dictionary<int, string>();
        var missing = new List<TaskLine>();
        foreach (var line in input.Lines)
        {
            var text = !answers.TryGetValue(line.N, out var answer) ? null : line.N > 0 ? PcAnswers.Line(line.Text, answer, input.Target) : PcAnswers.Title(answer);
            if (text is null) { missing.Add(line); continue; }
            if (line.N > 0) fresh[line.N] = text;
            else if (line.N == AiAnswers.ChapterTitle) await tx.ExecAsync("update chapters set title = $2 where id = $1", ct, task.Chapter, text);
            else await tx.ExecAsync("update stories set title = $2 where id = $1", ct, task.Story, text);
        }
        await tx.ExecAsync("update chapters set translated = translated || $2::jsonb where id = $1", ct, task.Chapter, JsonSerializer.Serialize(fresh));
        if (missing.Count > 0)
        {
            if (failures + 1 >= WorkerRules.MostFailures) await FailAsync(tx, task.Chapter, ct);
            else await AddAsync(tx, task.Story, task.Chapter, input with { Lines = missing }, failures + 1, ct);
            return Result.Success;
        }
        if ((await tx.QueryAsync("select 1 from worker_tasks where chapter_id = $1 and kind = 'translate' and id <> $2", static r => 1, ct, task.Chapter, task.Id)).Count > 0) return Result.Success;
        var done = Done(row.Translated);
        foreach (var (number, text) in fresh) done[number] = text;
        if (TranslateJob.Lines(row.Body).All(l => done.ContainsKey(l.Number))) await CompleteAsync(tx, jobs, task.Chapter, row.Body, done, ct);
        return Result.Success;
    }

    /// <summary>The PC could not do it: the chapter stops, its other translation tasks go. What is translated stays for the next try.</summary>
    public static async Task FailAsync(SqlTx tx, Guid chapter, CancellationToken ct)
    {
        await tx.ExecAsync("delete from worker_tasks where chapter_id = $1 and kind = 'translate'", ct, chapter);
        await tx.ExecAsync($"update chapters set state = '{Words.Failed}', error = $2 where id = $1 and state = '{Words.Translating}'", ct, chapter, TranslateJob.Failure);
    }

    /// <summary>The end of step 0, for both ways: the translation becomes the chapter's text, the original is kept and the split goes on.</summary>
    public static async Task CompleteAsync(SqlTx tx, Jobs jobs, Guid chapter, string body, IReadOnlyDictionary<int, string> done, CancellationToken ct)
    {
        var translation = body.Split('\n');
        foreach (var line in TranslateJob.Lines(body)) translation[line.Number - 1] = done[line.Number];
        var changed = await tx.ExecAsync($"update chapters set source = body, body = $2, translated = '{{}}', order_id = null, state = '{Words.Splitting}' where id = $1 and state = '{Words.Translating}'", ct,
            chapter, string.Join('\n', translation));
        if (changed == 1) await jobs.QueueAsync(tx, SplitJob.Name, chapter.ToString("N"), ct: ct);
    }
}
