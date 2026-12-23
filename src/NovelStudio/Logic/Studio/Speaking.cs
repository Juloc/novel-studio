namespace NovelStudio.Studio;

/// <summary>What a connected program speaks now, as SQL: <c>GET /now</c> and the page of the speaking program ask the same way (DATA-01).</summary>
internal static class Speaking
{
    /// <summary>
    /// The chapter of the task a program holds now, for a <c>lateral</c> join: <c>id</c>, <c>story_id</c>, <c>user_id</c>, <c>novel</c>, <c>title</c>. <paramref name="app"/> and <paramref name="now"/> are expressions of the statement around it.
    /// </summary>
    public static string Current(string app, string now) => $"""
        (select c.id, c.story_id, s.user_id, s.title as novel, c.title from worker_tasks t join chapters c on c.id = t.chapter_id join stories s on s.id = c.story_id
         where t.app_id = {app} and t.state = 'leased' and t.lease_until > {now} order by t.lease_until desc limit 1)
        """;

    /// <summary>For a <c>lateral</c> join after it: how many pieces (sentences) of that chapter there are and how many have their sound.</summary>
    public static string Count(string chapter) => $"""
        (select count(q.id)::int as total, count(x.hash)::int as done from pieces q left join sounds x on x.story_id = {chapter}.story_id and x.hash = q.sound where q.chapter_id = {chapter}.id)
        """;
}
