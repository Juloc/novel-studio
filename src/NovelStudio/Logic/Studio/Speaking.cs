namespace NovelStudio.Studio;

/// <summary>What a connected program speaks now and in which order tasks are given out, as SQL: <c>GET /now</c>, taking a task and the page of the speaking program ask the same way (DATA-01).</summary>
public static class Speaking
{
    /// <summary>A pause this long between two sounds ends a run: what was made before says nothing about the pace now.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The chapter of the task a program holds now, for a <c>lateral</c> join: <c>id</c>, <c>story_id</c>, <c>user_id</c>, <c>novel</c>, <c>title</c>, <c>kind</c> and <c>input</c> of the task. <paramref name="app"/> and <paramref name="now"/> are expressions of the statement around it.
    /// </summary>
    public static string Current(string app, string now) => $"""
        (select c.id, c.story_id, s.user_id, s.title as novel, c.title, t.kind, t.input from worker_tasks t join chapters c on c.id = t.chapter_id join stories s on s.id = c.story_id
         where t.app_id = {app} and t.state = 'leased' and t.lease_until > {now} order by t.lease_until desc limit 1)
        """;

    /// <summary>For a <c>lateral</c> join after it: how many pieces (sentences) of that chapter there are and how many have their sound.</summary>
    public static string Count(string chapter) => $"""
        (select count(q.id)::int as total, count(x.hash)::int as done from pieces q left join sounds x on x.story_id = {chapter}.story_id and x.hash = q.sound where q.chapter_id = {chapter}.id)
        """;

    /// <summary>All clips, then speaking, then mixing.</summary>
    public static string Kind(string task) => $"case {task}.kind when 'clip' then 0 when 'speak' then 1 else 2 end";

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
