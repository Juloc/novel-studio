namespace NovelStudio.Studio;

/// <summary>What a connected program speaks now and in which order tasks are given out, as SQL: <c>GET /now</c>, taking a task and the page of the speaking program ask the same way (DATA-01).</summary>
public static class Speaking
{
    /// <summary>A pause this long between two sounds ends a run: what was made before says nothing about the pace now.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The chapter of the task a program holds now, for a <c>lateral</c> join: <c>id</c>, <c>story_id</c>, <c>user_id</c>, <c>novel</c>, <c>title</c>, <c>kind</c> and <c>input</c> of the task, and <c>by_pc</c>: a chapter the PC translates or translated. <paramref name="app"/> and <paramref name="now"/> are expressions of the statement around it.
    /// </summary>
    public static string Current(string app, string now) => $"""
        (select c.id, c.story_id, s.user_id, s.title as novel, c.title, t.kind, t.input, coalesce(c.translate_by = '{Words.ByPc}' and c.source_lines > 0, false) as by_pc from worker_tasks t join chapters c on c.id = t.chapter_id join stories s on s.id = c.story_id
         where t.app_id = {app} and t.state = 'leased' and t.lease_until > {now} order by t.lease_until desc limit 1)
        """;

    /// <summary>
    /// For a <c>lateral</c> join after it: how many pieces (sentences) of that chapter there are and how many have their sound. While it is translated there are no pieces yet: then they are its lines and how many
    /// of them are translated, and <c>translating</c> says so.
    /// </summary>
    public static string Count(string chapter) => $"""
        (select h.state = '{Words.Translating}' as translating,
           case when h.state = '{Words.Translating}' then h.source_lines else count(q.id)::int end as total,
           case when h.state = '{Words.Translating}' then (select count(*)::int from jsonb_object_keys(h.translated)) else count(x.hash)::int end as done
         from chapters h left join pieces q on q.chapter_id = h.id left join sounds x on x.story_id = h.story_id and x.hash = q.sound where h.id = {chapter}.id group by h.id)
        """;

    /// <summary>All translating, then clips, then speaking, then mixing.</summary>
    public static string Kind(string task) => $"case {task}.kind when 'translate' then 0 when 'clip' then 1 when 'speak' then 2 else 3 end";

    /// <summary>
    /// How far in front a task stands (0: in its normal place). A voice belongs to the story: its clip counts as part of every chapter that needs the figure, so a chapter in front does not wait for a voice that is filed under another one.
    /// </summary>
    public static string Front(string task, string chapter) => $"""
        coalesce(case when {task}.kind = 'clip' then greatest({chapter}.front, (select max(o.front) from chapters o join pieces p on p.chapter_id = o.id join figures g on g.story_id = o.story_id and (g.id = p.figure_id or (p.figure_id is null and g.number = 0))
          where o.story_id = {task}.story_id and o.front is not null and g.id = ({task}.meta->>'figure')::uuid)) else {chapter}.front end, 0)
        """;

    /// <summary>The order in which tasks are given out: what a person moved to the front, then <see cref="Kind"/>, then the oldest chapter.</summary>
    public static string Order(string task, string chapter) => $"{Front(task, chapter)} desc, {Kind(task)}, {chapter}.created_at, {chapter}.id, {task}.created_at, {task}.id";

    /// <summary>
    /// Seconds until the last sentence has its sound, from the times at which the chapter's sounds were made (newest first): the pace of the latest run without a <see cref="Pause"/>.
    /// Null while the run has not two steps yet.
    /// </summary>
    public static long? Left(IReadOnlyList<DateTimeOffset> made, int open)
    {
        if (open <= 0 || made.Count == 0) return null;
        var run = 1;
        while (run < made.Count && made[run - 1] - made[run] <= Pause) run++;
        var first = made[run - 1];
        var seconds = (made[0] - first).TotalSeconds;
        // the sounds of the first step are where the clock starts, they are not part of the pace
        var after = made.Take(run).Count(at => at > first);
        return seconds > 0 && after > 0 ? (long)Math.Ceiling(open * seconds / after) : null;
    }
}
