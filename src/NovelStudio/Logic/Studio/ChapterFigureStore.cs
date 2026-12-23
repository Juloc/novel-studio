using System.Text.RegularExpressions;
using Base.Data;

namespace NovelStudio.Studio;

/// <summary>Which figures a chapter has and how often its text names them (PIPELINE "2a. Check the figures"). The count is made once by code and stored, never on a request.</summary>
public static class ChapterFigureStore
{
    /// <summary>How often the text names one of the names as whole words; the longest name wins, so "Oma Hedda" is not also counted as "Hedda".</summary>
    public static int Count(string text, IEnumerable<string> names)
    {
        var parts = names.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Length).Select(Regex.Escape).ToList();
        if (parts.Count == 0) return 0;
        const string letter = @"[\p{L}\p{M}\p{Nd}]";
        return Regex.Count(text, $"(?<!{letter})(?:{string.Join('|', parts)})(?!{letter})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));
    }

    /// <summary>Gives every figure the chapter's text names its row (new rows are not fresh) and counts the rows again. The caller has locked the story, which is the chapter's.</summary>
    public static async Task ListAsync(SqlTx tx, Guid story, Guid chapter, CancellationToken ct)
    {
        var body = (await tx.QueryAsync("select body from chapters where id = $1 and story_id = $2", static r => r.GetString(0), ct, chapter, story))[0];
        var listed = (await tx.QueryAsync("select figure_id from chapter_figures where chapter_id = $1", static r => r.GetGuid(0), ct, chapter)).ToHashSet();
        foreach (var f in (await StudioStore.FiguresAsync(tx, story, ct)).Where(f => f.Number > 0))
        {
            var count = Count(body, f.Aliases.Prepend(f.Name));
            if (count == 0 && !listed.Contains(f.Id)) continue;
            await tx.ExecAsync("insert into chapter_figures (chapter_id, figure_id, mentions) values ($1, $2, $3) on conflict (chapter_id, figure_id) do update set mentions = excluded.mentions", ct,
                chapter, f.Id, count);
        }
    }

    /// <summary>After a figure's names changed: its count in every chapter that lists it. The caller has checked whose figure it is.</summary>
    public static async Task RecountAsync(SqlTx tx, Guid figure, CancellationToken ct)
    {
        var rows = await tx.QueryAsync("""
            select c.id, c.body, f.name, f.aliases from chapter_figures x join chapters c on c.id = x.chapter_id join figures f on f.id = x.figure_id where x.figure_id = $1
            """, static r => (Chapter: r.GetGuid(0), Body: r.GetString(1), Name: r.GetString(2), Aliases: r.GetFieldValue<string[]>(3)), ct, figure);
        foreach (var row in rows)
            await tx.ExecAsync("update chapter_figures set mentions = $3 where chapter_id = $1 and figure_id = $2", ct, row.Chapter, figure, Count(row.Body, row.Aliases.Prepend(row.Name)));
    }
}
