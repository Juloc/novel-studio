using System.Text;

namespace NovelStudio.Studio;

/// <summary>One piece of a chapter. <see cref="Start"/> and <see cref="Length"/> are the place in the source; <see cref="Text"/> is what is spoken (without the marks).</summary>
public sealed record SplitPiece(int Number, string Kind, int Start, int Length, int Paragraph, string Text, bool Unsure, bool BreakAfter);

/// <summary>
/// Cuts a chapter into narration, speech and thought at the quotation marks (PIPELINE "1. Split"). Pure code. A line is a paragraph. Nothing gets lost: what lies between two pieces
/// holds no letter and no digit (marks, punctuation, white space, break lines). A stretch without a letter or digit (the comma between two quotes) is therefore no piece.
/// </summary>
public static class Splitter
{
    public const int LongestPiece = 300;

    private const string Breaks = "*-=~_#•·◇◆○●★☆⁂";

    public static List<SplitPiece> Split(string source)
    {
        var pieces = new List<SplitPiece>();
        var paragraph = 0;
        var at = 0;
        while (at <= source.Length)
        {
            var end = source.IndexOf('\n', at);
            if (end < 0) end = source.Length;
            var line = source.AsSpan(at, end - at);
            if (IsBreak(line))
            {
                if (pieces.Count > 0) pieces[^1] = pieces[^1] with { BreakAfter = true };
            }
            else if (!line.IsWhiteSpace())
            {
                Paragraph(source, at, end, paragraph, pieces);
                paragraph++;
            }
            at = end + 1;
        }
        return pieces;
    }

    internal static bool IsBreak(ReadOnlySpan<char> line)
    {
        var count = 0;
        var strong = false;
        foreach (var c in line)
        {
            if (char.IsWhiteSpace(c)) continue;
            if (!Breaks.Contains(c)) return false;
            count++;
            strong |= c is '⁂' or '◇' or '◆';
        }
        return count >= 3 || (strong && count > 0);
    }

    // the mark that opens (outside speech), what closes it and what it is
    private static (string Closers, string Kind)? Opening(char c) => c switch
    {
        '„' => ("“”", Words.Speech),
        '“' => ("”", Words.Speech),
        '»' => ("«", Words.Speech),
        '«' => ("»", Words.Speech),
        '"' => ("\"", Words.Speech),
        '「' => ("」", Words.Speech),
        '『' => ("』", Words.Speech),
        '‚' => ("‘", Words.Thought),
        '›' => ("‹", Words.Thought),
        '‹' => ("›", Words.Thought),
        _ => null,
    };

    private static void Paragraph(string source, int from, int to, int paragraph, List<SplitPiece> pieces)
    {
        var start = from;
        var open = '\0';
        var closers = "";
        var kind = Words.Narration;
        var depth = 0;
        for (var i = from; i < to; i++)
        {
            var c = source[i];
            if (open == '\0')
            {
                if (Opening(c) is not { } mark) continue;
                Add(source, start, i, paragraph, Words.Narration, false, pieces);
                (open, closers, kind, depth, start) = (c, mark.Closers, mark.Kind, 0, i + 1);
            }
            else if (closers.Contains(c))
            {
                if (depth > 0) { depth--; continue; }
                Add(source, start, i, paragraph, kind, false, pieces);
                (open, closers, kind, start) = ('\0', "", Words.Narration, i + 1);
            }
            // the same mark again inside: a quote inside a quote, whose closer belongs to it
            else if (c == open) depth++;
        }
        Add(source, start, to, paragraph, kind, open != '\0', pieces);
    }

    private static void Add(string source, int from, int to, int paragraph, string kind, bool unsure, List<SplitPiece> pieces)
    {
        Trim(source, ref from, ref to, kind == Words.Narration);
        if (!HasWord(source, from, to)) return;
        while (to - from > LongestPiece)
        {
            var cut = Cut(source, from, to);
            var a = from;
            var b = cut;
            Trim(source, ref a, ref b, false);
            if (HasWord(source, a, b)) pieces.Add(Make(source, a, b, paragraph, kind, unsure, pieces.Count));
            from = cut;
            Trim(source, ref from, ref to, kind == Words.Narration);
        }
        if (HasWord(source, from, to)) pieces.Add(Make(source, from, to, paragraph, kind, unsure, pieces.Count));
    }

    private static SplitPiece Make(string source, int from, int to, int paragraph, string kind, bool unsure, int number)
    {
        var text = new StringBuilder(to - from);
        for (var i = from; i < to; i++)
        {
            if (!char.IsWhiteSpace(source[i])) text.Append(source[i]);
            else if (text.Length > 0 && text[^1] != ' ') text.Append(' ');
        }
        return new SplitPiece(number + 1, kind, from, to - from, paragraph, text.ToString(), unsure, false);
    }

    // white space at both ends; narration also loses the punctuation in front that belongs to the quote before it (", sagte Mira,")
    private static void Trim(string source, ref int from, ref int to, bool narration)
    {
        while (from < to && (char.IsWhiteSpace(source[from]) || (narration && (source[from] is ',' or ';' or ':' || (source[from] == '.' && (from + 1 >= to || source[from + 1] != '.')))))) from++;
        while (to > from && char.IsWhiteSpace(source[to - 1])) to--;
    }

    private static bool HasWord(string source, int from, int to)
    {
        for (var i = from; i < to; i++)
            if (char.IsLetterOrDigit(source[i]) || char.IsSurrogate(source[i])) return true;
        return false;
    }

    /// <summary>Where to cut a long stretch: after the last end of a sentence within the limit, else after a comma, else at a space, else at the limit.</summary>
    private static int Cut(string source, int from, int to)
    {
        var limit = Math.Min(to, from + LongestPiece);
        foreach (var marks in new[] { ".!?…", ",;:" })
            for (var i = limit - 1; i > from; i--)
            {
                if (!marks.Contains(source[i])) continue;
                var after = i + 1;
                while (after < limit && source[after] is '"' or '“' or '”' or '»' or '«' or ')' or '‘' or '’') after++;
                if (after >= to || char.IsWhiteSpace(source[after])) return after;
            }
        for (var i = limit - 1; i > from; i--)
            if (char.IsWhiteSpace(source[i])) return i;
        return char.IsHighSurrogate(source[limit - 1]) ? limit - 1 : limit;
    }
}
