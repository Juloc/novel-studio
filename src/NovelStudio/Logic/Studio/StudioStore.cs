using Base.Data;
using Npgsql;

namespace NovelStudio.Studio;

/// <summary>The rows the planner and the jobs read, in one place (DATA-01). They run inside the caller's transaction, after the story was locked.</summary>
internal static class StudioStore
{
    public static async Task<List<Figure>> FiguresAsync(SqlTx tx, Guid story, CancellationToken ct) => await tx.QueryAsync(
        "select id, number, name, aliases, sex, age, role, voice, seed from figures where story_id = $1 order by number", ReadFigure, ct, story);

    public static Figure ReadFigure(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetInt32(1), r.GetString(2), r.GetFieldValue<string[]>(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7), r.IsDBNull(8) ? null : r.GetInt32(8));

    public const string PieceColumns = "id, number, kind, paragraph, break_after, body, figure_id, mood, sure, split_unsure, rule_figure, by_person, ai_done, looked, roll, sound";

    public static Piece ReadPiece(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetInt32(1), r.GetString(2), r.GetInt32(3), r.GetBoolean(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetGuid(6), r.GetString(7), r.GetBoolean(8),
        r.GetBoolean(9), r.IsDBNull(10) ? null : r.GetGuid(10), r.GetBoolean(11), r.GetBoolean(12), r.GetBoolean(13), r.GetInt32(14), r.IsDBNull(15) ? null : r.GetString(15));

    public static async Task<List<Piece>> PiecesAsync(SqlTx tx, Guid chapter, CancellationToken ct) =>
        await tx.QueryAsync($"select {PieceColumns} from pieces where chapter_id = $1 order by number", ReadPiece, ct, chapter);

    /// <summary>Locks the story until the transaction ends, so two writes of one story never plan at once. False: there is no such story.</summary>
    public static async Task<bool> LockAsync(SqlTx tx, Guid story, CancellationToken ct) =>
        (await tx.QueryAsync("select 1 from stories where id = $1 for update", static r => true, ct, story)).Count == 1;

    /// <summary>The narrator of a new story (figure 0).</summary>
    public static Task AddNarratorAsync(SqlTx tx, Guid story, string language, CancellationToken ct) => tx.ExecAsync(
        "insert into figures (id, story_id, number, name, sex, age, voice) values ($1, $2, 0, $3, 'male', 'adult', $4)", ct, Base.Core.Ids.New(), story, Voices.NarratorName, Voices.NarratorVoice(language)).AsTask();
}
