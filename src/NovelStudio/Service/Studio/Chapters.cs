using Base.Core;
using Base.Service;
using Base.Web;
using Base.Web.Settings;

namespace NovelStudio.Studio;

/// <param name="Story">The story the chapter belongs to; null with <paramref name="StoryTitle"/> makes a new one.</param>
/// <param name="Language">The language of a new story, <c>de</c> or <c>en</c>.</param>
public sealed record NewChapter(string Title, string Text, Guid? Story = null, string? StoryTitle = null, string Language = "de");

/// <summary>The one button (PIPELINE): the text is stored and the jobs are queued in the same write, so the chapter goes to the finished audio play by itself.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class CreateChapter(Jobs jobs) : Service<NewChapter, Guid>
{
    public const int LongestText = 400_000;

    public override ServiceInfo Info => new(Op.Write, Words.WritePermission);

    private static (string Title, string Text, string StoryTitle, Validator Check) Clean(NewChapter input)
    {
        var v = new Validator();
        var title = v.OptionalText("title", input.Title, 200);
        // a browser sends line ends as CR LF; the splitter and the limit count one character for each
        var text = v.Text("text", (input.Text ?? "").Replace("\r\n", "\n").Replace('\r', '\n'), LongestText, multiline: true);
        if (v.Ok && Splitter.Split(text).Count == 0) v.Fail("text", Validator.Required);
        var story = "";
        if (input.Story is null)
        {
            story = v.OptionalText("storyTitle", input.StoryTitle, 200);
            v.OneOf("language", input.Language, Words.Languages);
        }
        return (title, text, story, v);
    }

    /// <summary>The first line of the text when it looks like a heading (short, not somebody speaking), else null.</summary>
    public static string? HeadingOf(string text)
    {
        var line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        if (line is null || line.Length > 60 || "\"'\u201e\u201c\u201d\u00bb\u00ab\u201a\u2018\u203a\u2039\u300c\u300e*-\u2014\u2013".Contains(line[0]) || line.Any(char.IsControl)) return null;
        line = line.TrimEnd('.', ':', ',', ';', ' ');
        return line.Any(char.IsLetterOrDigit) ? line : null;
    }

    protected override Error? Validate(NewChapter input) => Clean(input).Check.Error;

    protected override async ValueTask<Result<Guid>> Run(Call<NewChapter> c)
    {
        var (title, text, storyTitle, _) = Clean(c.In);
        var story = c.In.Story ?? Ids.New();
        var heading = HeadingOf(text);
        var language = c.In.Language;
        if (c.In.Story is null)
        {
            if (storyTitle.Length == 0) storyTitle = heading ?? (language == "en" ? "New story" : "Neue Geschichte");
            await c.Tx.ExecAsync("insert into stories (id, user_id, title, language) values ($1, $2, $3, $4)", c.Ct, story, c.UserId, storyTitle, language);
            await StudioStore.AddNarratorAsync(c.Tx, story, language, c.Ct);
        }
        else
        {
            var found = await c.Tx.QueryAsync("select language from stories where id = $1 and user_id = $2 for update", static r => r.GetString(0), c.Ct, story, c.UserId);
            if (found.Count == 0) return Error.NotFound();
            language = found[0];
        }
        // what did not come from the person may be translated with the text
        var (titleFromText, storyFromText) = (title.Length == 0, c.In.Story is null && string.IsNullOrWhiteSpace(c.In.StoryTitle));
        var foreign = SourceLanguage.Differs(text, language);
        if (title.Length == 0) title = heading ?? "";
        var id = Ids.New();
        await c.Tx.ExecAsync($"""
            insert into chapters (id, story_id, number, title, body, state, source_lines, title_from_text, story_from_text, translate_by)
            select $1, $2, coalesce(max(number), 0) + 1, case when $3 = '' then $5 || ' ' || (coalesce(max(number), 0) + 1) else $3 end, $4, $6, $7, $8, $9,
              case when $7 > 0 then {TranslateWay.OfPerson("$10")} end
            from chapters where story_id = $2
            """, c.Ct, id, story, title, text, language == "en" ? "Chapter" : "Kapitel",
            foreign ? Words.Translating : Words.Splitting, foreign ? TranslateJob.Lines(text).Count : 0, titleFromText, storyFromText, c.UserId);
        await jobs.QueueAsync(c.Tx, foreign ? TranslateJob.Name : SplitJob.Name, id.ToString("N"), ct: c.Ct);
        return id;
    }
}

/// <param name="After">The id of the last chapter of the page before.</param>
public sealed record ChaptersQuery(Guid? After = null, int Limit = PageRequest.DefaultLimit);

/// <param name="Way">How far it is; the same numbers as in <see cref="ChapterView"/>, so the list and the page of the chapter show the same share.</param>
public sealed record ChapterHead(Guid Id, Guid Story, string StoryTitle, int Number, string Title, string State, double? Seconds, ChapterWay Way);

/// <summary>The numbers the progress of a running chapter is counted from (see <see cref="ChapterView"/> for each).</summary>
/// <remarks><c>ToTranslate</c> is the number of lines of a chapter that is or was translated (else 0) and <c>Translated</c> how many of them are done.</remarks>
public readonly record struct ChapterWay(string State, string Ai, int Pieces, int Sounds, int Spoken, int Asked, int Voices, int Voiced, int ToTranslate, int Translated);

/// <summary>The person's chapters, newest first, one bounded page.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class ReadChapters : Service<ChaptersQuery, IReadOnlyList<ChapterHead>>
{
    public override ServiceInfo Info => new(Op.Read, Words.ReadPermission);

    protected override async ValueTask<Result<IReadOnlyList<ChapterHead>>> Run(Call<ChaptersQuery> c) => await c.Sql.QueryAsync("""
        select c.id, c.story_id, c.story_title, c.number, c.title, c.state, c.ai, p.seconds, n.pieces, n.sounds, n.spoken, n.asked, n.voices, n.voiced,
          c.source_lines, (select count(*)::int from jsonb_object_keys(c.translated))
        from (select q.id, q.story_id, s.title as story_title, q.number, q.title, q.state, q.ai, q.play_id, q.source_lines, q.translated from chapters q join stories s on s.id = q.story_id
              where s.user_id = $1 and ($2::uuid is null or q.id < $2) order by q.id desc limit $3) c
        left join plays p on p.id = c.play_id
        cross join lateral (select count(q.id)::int as pieces, count(x.hash)::int as sounds,
            (count(q.id) filter (where q.kind <> 'narration'))::int as spoken, (count(q.id) filter (where q.kind <> 'narration' and q.ai_done))::int as asked,
            (count(distinct q.figure_id))::int as voices, (count(distinct q.figure_id) filter (where g.seed is not null))::int as voiced
          from pieces q left join sounds x on x.story_id = c.story_id and x.hash = q.sound left join figures g on g.id = q.figure_id where q.chapter_id = c.id) n
        order by c.id desc
        """, static r => new ChapterHead(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetInt32(3), r.GetString(4), r.GetString(5), r.IsDBNull(7) ? null : r.GetDouble(7),
            new ChapterWay(r.GetString(5), r.GetString(6), r.GetInt32(8), r.GetInt32(9), r.GetInt32(10), r.GetInt32(11), r.GetInt32(12), r.GetInt32(13), r.GetInt32(14), r.GetInt32(15))),
        c.Ct, c.UserId, c.In.After, Math.Clamp(c.In.Limit, 1, PageRequest.MaxLimit));
}

/// <param name="Sounds">How many pieces have their sound: the progress of the speaking.</param>
/// <param name="Unsure">Pieces whose speaker is not sure.</param>
/// <param name="WrongSound">Pieces whose sound still has wrong words.</param>
/// <param name="PlaySeconds">The length of the audio play; null while there is none.</param>
/// <param name="Spoken">Pieces that are speech or thought, and <paramref name="Asked"/> of them the AI has answered.</param>
/// <param name="Voices">Figures the chapter uses, and <paramref name="Voiced"/> of them have their voice.</param>
/// <param name="AiWait">The AI is used up or busy: the next try is then.</param>
/// <param name="PcWorking">The worker holds a task of this story now.</param>
/// <param name="PcSeen">A program on a PC that can speak asked lately (not one that is setting itself up or has a problem).</param>
/// <param name="Figured">Pieces that a figure says, not the narrator.</param>
/// <param name="LargeOrders">Large AI jobs are allowed now.</param>
/// <param name="ToTranslate">Lines of a chapter that is or was translated, and <paramref name="Translated"/> of them are done.</param>
/// <param name="Language">The language of the story.</param>
/// <param name="Foreign">The chapter was split from a text in another language: it can be translated (<see cref="TranslateChapter"/>).</param>
public sealed record ChapterView(Guid Id, Guid Story, string StoryTitle, int Number, string Title, string State, string Ai, string? AiNote, string? Error, int Pieces, int Sounds, int Unsure, int WrongSound, double? PlaySeconds,
    int Spoken, int Asked, int Voices, int Voiced, DateTimeOffset? AiWait, bool PcWorking, bool PcSeen, int Figured, bool LargeOrders,
    int ToTranslate, int Translated, string Language, bool Foreign)
{
    public ChapterWay Way => new(State, Ai, Pieces, Sounds, Spoken, Asked, Voices, Voiced, ToTranslate, Translated);

    /// <summary>The figures step listed the chapter's figures (not for a chapter from before that).</summary>
    public bool Listed { get; init; }

    public IReadOnlyList<ChapterFigure> Figures { get; init; } = [];

    /// <summary>The person's setting: a chapter with new figures waits.</summary>
    public bool Waits { get; init; } = true;

    /// <summary>Who translates or translated it, <c>pc</c> or <c>claude</c>; null: it was never translated.</summary>
    public string? TranslateBy { get; init; }

    /// <summary>The text is the translation and the original is kept.</summary>
    public bool HasOriginal { get; init; }

    /// <summary>The first lines of a translated chapter without an audio play, to judge the translation; empty otherwise (<see cref="StoryText.Preview"/>).</summary>
    public IReadOnlyList<string> Preview { get; init; } = [];

    /// <summary>The text holds more than <see cref="Preview"/> shows.</summary>
    public bool PreviewCut { get; init; }

    /// <summary>"Translate with Claude" is offered and allowed: the PC translated or translates it, and no job is working on it.</summary>
    public bool CanUseClaude => TranslateBy == Words.ByPc && State is not (Words.Splitting or Words.Figures or Words.Labelling)
        && (HasOriginal || State == Words.Translating || (State == Words.Failed && Error == TranslateJob.Failure));
}

/// <param name="Fresh">New in this chapter.</param>
/// <param name="Mentions">How often the text names it.</param>
public sealed record ChapterFigure(Guid Id, string Name, string Sex, string Age, string Role, bool Fresh, int Mentions, bool ByHand);

/// <summary>One chapter with its progress and what it waits for.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class ReadChapter(TimeProvider clock, SettingRules rules) : Service<Guid, ChapterView>
{
    /// <summary>A worker that asked within this time counts as there (it asks every few seconds, the time is stored at most once a minute).</summary>
    public static readonly TimeSpan Lately = TimeSpan.FromMinutes(3);

    public override ServiceInfo Info => new(Op.Read, Words.ReadPermission);

    protected override async ValueTask<Result<ChapterView>> Run(Call<Guid> c)
    {
        var now = clock.GetUtcNow();
        // one trip for the three reads; each names the owner
        var batch = c.Sql.Batch();
        var found = batch.Add("""
            select c.id, s.id, s.title, c.number, c.title, c.state, c.ai, c.ai_note, c.error,
              count(p.id)::int, count(n.hash)::int, (count(p.id) filter (where not p.sure))::int, (count(p.id) filter (where n.words < 1))::int, max(y.seconds),
              (count(p.id) filter (where p.kind <> 'narration'))::int, (count(p.id) filter (where p.kind <> 'narration' and p.ai_done))::int,
              (count(distinct p.figure_id))::int, (count(distinct p.figure_id) filter (where g.seed is not null))::int,
              (select max(j.run_after) from jobs j where j.kind in ('novel.translate', 'novel.split', 'novel.figures', 'novel.label') and j.key = replace(c.id::text, '-', '') and j.state = 'waiting' and j.run_after > $3),
              exists (select 1 from worker_tasks t where t.story_id = s.id and t.state = 'leased' and t.lease_until > $3 and (c.state <> 'translating' or t.chapter_id = c.id)),
              exists (select 1 from speaking_programs k join connected_apps a on a.id = k.app_id where a.revoked_at is null and 'speak' = any(a.scopes) and k.seen_at > $4 and coalesce(k.phase, 'ready') not in ('setup', 'problem')),
              (count(p.id) filter (where g.number > 0))::int,
              exists (select 1 from instance_settings i where i.key = 'ai.order_calls' and i.value::text <> '0'),
              c.source_lines, (select count(*)::int from jsonb_object_keys(c.translated)), s.language,
              case when c.source is null and (c.labelled or c.state = 'failed') then left(c.body, $5) else '' end, c.figures_listed, c.translate_by, c.source is not null,
              case when c.source is not null and c.state <> 'translating' and c.play_id is null then left(c.body, $6) else '' end
            from chapters c join stories s on s.id = c.story_id
            left join pieces p on p.chapter_id = c.id left join figures g on g.id = p.figure_id left join sounds n on n.story_id = s.id and n.hash = p.sound left join plays y on y.id = c.play_id
            where c.id = $2 and s.user_id = $1 group by c.id, s.id
            """, static r => WithPreview(r.GetString(30), new ChapterView(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetInt32(3), r.GetString(4), r.GetString(5), r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8),
                r.GetInt32(9), r.GetInt32(10), r.GetInt32(11), r.GetInt32(12), r.IsDBNull(13) ? null : r.GetDouble(13),
                r.GetInt32(14), r.GetInt32(15), r.GetInt32(16), r.GetInt32(17), r.IsDBNull(18) ? null : r.GetFieldValue<DateTimeOffset>(18), r.GetBoolean(19), r.GetBoolean(20), r.GetInt32(21), r.GetBoolean(22),
                r.GetInt32(23), r.GetInt32(24), r.GetString(25), SourceLanguage.Differs(r.GetString(26), r.GetString(25))) { Listed = r.GetBoolean(27), TranslateBy = r.IsDBNull(28) ? null : r.GetString(28), HasOriginal = r.GetBoolean(29) }), c.UserId, c.In, now, now - Lately, SourceLanguage.Sample, StoryText.PreviewRead);
        var figures = batch.Add("""
            select f.id, f.name, f.sex, f.age, f.role, x.fresh, x.mentions, f.by_hand from chapter_figures x join figures f on f.id = x.figure_id join chapters c on c.id = x.chapter_id join stories s on s.id = c.story_id
            where c.id = $1 and s.user_id = $2 order by f.number
            """, static r => new ChapterFigure(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetBoolean(5), r.GetInt32(6), r.GetBoolean(7)), c.In, c.UserId);
        var own = batch.AddPerson(c.UserId);
        await batch.RunAsync(c.Ct);
        if (found.Items.Count != 1) return Error.NotFound();
        var waits = SettingsRead.Declared(own, rules, SettingScope.Person).GetValueOrDefault(Words.WaitSetting) != "false";
        return found.Items[0] with { Figures = figures.Items, Waits = waits };
    }

    private static ChapterView WithPreview(string start, ChapterView chapter)
    {
        var (lines, cut) = StoryText.Preview(start);
        return chapter with { Preview = lines, PreviewCut = cut };
    }
}

/// <param name="After">The number of the last piece of the page before (0: from the start).</param>
public sealed record PiecesQuery(Guid Chapter, int After = 0, int Limit = 100, bool Unsure = false);

/// <param name="Figure">The number of the figure that says it.</param>
/// <param name="Start">The place of the piece in the chapter's text.</param>
/// <param name="HasSound">The sound of the piece as it is now is made.</param>
/// <param name="PlayStart">Where it begins in the audio play, in seconds; null when the play does not hold it.</param>
public sealed record PieceView(Guid Id, int Number, string Kind, int Start, int Length, string Text, int? Figure, string Mood, bool Sure, bool ByPerson, bool HasSound, bool WrongSound, double? PlayStart, string? Speaker);

/// <summary>The pieces of a chapter in order, one bounded page.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class ReadPieces : Service<PiecesQuery, IReadOnlyList<PieceView>>
{
    public override ServiceInfo Info => new(Op.Read, Words.ReadPermission);

    protected override async ValueTask<Result<IReadOnlyList<PieceView>>> Run(Call<PiecesQuery> c)
    {
        var rows = await c.Sql.QueryAsync("""
            select p.id, p.number, p.kind, p.start, p.length, p.body, f.number, p.mood, p.sure, p.by_person, n.hash is not null, coalesce(n.words < 1, false), (y.starts ->> replace(p.id::text, '-', ''))::double precision, f.name
            from chapters c join stories s on s.id = c.story_id and s.user_id = $1
            left join pieces p on p.chapter_id = c.id and p.number > $3 and (not $5 or not p.sure)
            left join figures f on f.id = p.figure_id left join sounds n on n.story_id = s.id and n.hash = p.sound left join plays y on y.id = c.play_id
            where c.id = $2 order by p.number limit $4
            """, static r => r.IsDBNull(0) ? null : new PieceView(r.GetGuid(0), r.GetInt32(1), r.GetString(2), r.GetInt32(3), r.GetInt32(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetInt32(6),
                r.GetString(7), r.GetBoolean(8), r.GetBoolean(9), r.GetBoolean(10), r.GetBoolean(11), r.IsDBNull(12) ? null : r.GetDouble(12), r.IsDBNull(13) ? null : r.GetString(13)),
            c.Ct, c.UserId, c.In.Chapter, c.In.After, Math.Clamp(c.In.Limit, 1, 200), c.In.Unsure);
        if (rows.Count == 0) return Error.NotFound();
        return rows.OfType<PieceView>().ToList();
    }
}

/// <summary>A translated text as the chapter's page shows it: its lines that hold something, a very long one cut at a space.</summary>
public static class StoryText
{
    public const int PreviewLines = 6, PreviewLine = 600, PreviewRead = 8_000;

    /// <summary>The longest paragraph and the most one page of the whole text holds (the page keeps its budget of 100 kB also when every character is encoded).</summary>
    public const int Longest = 4_000, PageChars = 12_000, PageLines = 200;

    private static IEnumerable<string> Lines(string text, int longest)
    {
        foreach (var line in text.Split('\n'))
        {
            var rest = line.Trim();
            while (rest.Length > longest)
            {
                var at = rest.LastIndexOf(' ', longest);
                if (at < longest / 2) at = char.IsHighSurrogate(rest[longest - 1]) ? longest - 1 : longest;
                yield return rest[..at].TrimEnd();
                rest = rest[at..].TrimStart();
            }
            if (rest.Length > 0) yield return rest;
        }
    }

    /// <summary>The first lines of <paramref name="start"/>, the beginning of the text, and whether the text holds more.</summary>
    public static (IReadOnlyList<string> Lines, bool Cut) Preview(string start)
    {
        var all = Lines(start, int.MaxValue).Take(PreviewLines + 1).ToList();
        var cut = all.Count > PreviewLines || start.Length >= PreviewRead;
        var lines = all.Take(PreviewLines).Select(line =>
        {
            if (line.Length <= PreviewLine) return line;
            cut = true;
            return Lines(line, PreviewLine).First() + " …";
        }).ToList();
        return (lines, cut);
    }

    /// <summary>One page of the whole text from the line <paramref name="after"/> on, and where the next page starts (null: this was the last).</summary>
    public static (IReadOnlyList<string> Lines, int? Next) Page(string text, int after)
    {
        var page = new List<string>();
        var (at, size) = (0, 0);
        foreach (var line in Lines(text, Longest))
        {
            if (at++ < after) continue;
            if (page.Count > 0 && (page.Count == PageLines || size + line.Length > PageChars)) return (page, after + page.Count);
            page.Add(line);
            size += line.Length;
        }
        return (page, null);
    }
}

public sealed record TextQuery(Guid Chapter, int After = 0);

public sealed record TextPage(IReadOnlyList<string> Lines, int? Next);

/// <summary>The whole translated text of a chapter, one bounded page at a time; only for its owner, and only once the translation is done.</summary>
[NoTool("the studio is worked by its pages")]
public sealed class ReadTranslatedText : Service<TextQuery, TextPage>
{
    public override ServiceInfo Info => new(Op.Read, Words.ReadPermission);

    protected override async ValueTask<Result<TextPage>> Run(Call<TextQuery> c)
    {
        var found = await c.Sql.QueryAsync("""
            select c.body from chapters c join stories s on s.id = c.story_id
            where c.id = $1 and s.user_id = $2 and c.source is not null and c.state <> 'translating'
            """, static r => r.GetString(0), c.Ct, c.In.Chapter, c.UserId);
        if (found.Count == 0) return Error.NotFound();
        var (lines, next) = StoryText.Page(found[0], Math.Max(0, c.In.After));
        return new TextPage(lines, next);
    }
}
