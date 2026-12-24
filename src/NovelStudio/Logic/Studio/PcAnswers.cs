using System.Text;

namespace NovelStudio.Studio;

/// <summary>
/// The answers of the translation on the person's PC, made usable by code (PIPELINE "0. Translate"): the app checks and never trusts the worker. The model there answers with straight quotes and sometimes adds
/// who said a line that is only speech. Pure code.
/// </summary>
public static class PcAnswers
{
    /// <summary>A task for the PC holds at most so many lines and, but for one long line, so many characters.</summary>
    public const int LinesPerTask = 18, CharsPerTask = 1500;

    // every mark that may stand around speech; the single ones are left alone, an apostrophe is one of them
    private const string Marks = "\"“”„»«「」『』";

    /// <summary>Whole lines, in order, in small batches.</summary>
    public static List<List<(int Number, string Text)>> Batches(IReadOnlyList<(int Number, string Text)> lines)
    {
        var batches = new List<List<(int, string)>>();
        var size = 0;
        foreach (var line in lines)
        {
            if (batches.Count == 0 || batches[^1].Count >= LinesPerTask || size + line.Text.Length > CharsPerTask) { batches.Add([]); size = 0; }
            batches[^1].Add(line);
            size += line.Text.Length;
        }
        return batches;
    }

    /// <summary>One translated line as it may be kept, or null when it cannot: empty, or with kana, hangul or ideographs left.</summary>
    /// <param name="source">The line as it stood in the original.</param>
    /// <param name="language">The language of the story.</param>
    public static string? Line(string source, string answer, string language)
    {
        var text = OneLine(answer);
        var (open, close, inOpen, inClose) = language == "en" ? ('“', '”', '‘', '’') : ('„', '“', '‚', '‘');
        var from = source.Trim();
        var speech = IsWhole(from, '「', '」');
        var thought = !speech && IsWhole(from, '『', '』');
        var converted = Convert(speech || thought ? Unsingle(text) : text, open, close, inOpen, inClose);
        if (speech || thought)
        {
            var inner = Inside(converted, open, close, inOpen, inClose).Trim().TrimEnd(',').Trim();
            if (inner.Length == 0) return null;
            converted = (speech ? open : inOpen) + inner + (speech ? close : inClose);
        }
        return converted.Any(char.IsLetterOrDigit) && !converted.Any(SourceLanguage.IsEastAsian) ? converted : null;
    }

    /// <summary>A title: one line without marks and without a full stop, at most as long as a title of the AI.</summary>
    public static string? Title(string answer)
    {
        var text = new string([.. OneLine(answer).Where(c => !Marks.Contains(c) && c is not ('‚' or '‘' or '‹' or '›'))]).Trim().TrimEnd('.').TrimEnd();
        if (text.Length > AiAnswers.LongestTitle) text = text[..AiAnswers.LongestTitle].TrimEnd();
        return text.Any(char.IsLetterOrDigit) && !text.Any(SourceLanguage.IsEastAsian) ? text : null;
    }

    private static string OneLine(string answer) => new string([.. answer.Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c)]).Trim();

    // the line is one pair of marks and nothing else: 「a」と「b」 is not
    private static bool IsWhole(string line, char open, char close)
    {
        if (line.Length < 2 || line[0] != open || line[^1] != close) return false;
        var depth = 0;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == open) depth++;
            else if (line[i] == close && --depth == 0) return i == line.Length - 1;
        }
        return false;
    }

    // the model puts a thought between single straight quotes, 'so': around a line that is only speech or a thought they are read as its marks. An apostrophe inside stands between letters
    private static string Unsingle(string text)
    {
        if (text.Length < 2 || text[0] is not ('\'' or '‚' or '‘')) return text;
        for (var i = text.Length - 1; i > 0; i--)
            if (text[i] is '\'' or '‘' or '’' && (i == text.Length - 1 || !char.IsLetter(text[i + 1])))
                return "\"" + text[1..i] + "\"" + text[(i + 1)..];
        return text;
    }

    // every pair of marks becomes the pair of the story's language; a pair inside another one the single marks. Whether a mark opens is read from what stands around it: the model mixes all kinds
    private static string Convert(string text, char open, char close, char inOpen, char inClose)
    {
        var made = new StringBuilder(text.Length);
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (!Marks.Contains(c)) { made.Append(c); continue; }
            if (Opens(text, i)) made.Append(depth++ == 0 ? open : inOpen);
            else made.Append((depth = Math.Max(0, depth - 1)) == 0 ? close : inClose);
        }
        return made.ToString();
    }

    private static bool Opens(string text, int at)
    {
        if (text[at] is '„' or '「' or '『') return true;
        if (text[at] is '」' or '』') return false;
        var before = at == 0 ? ' ' : text[at - 1];
        var after = at + 1 < text.Length ? text[at + 1] : ' ';
        return !char.IsWhiteSpace(after) && (char.IsWhiteSpace(before) || "([{—–:„“\"»«‚".Contains(before));
    }

    // what stood inside the quotes; what follows the closing mark ("sagte Mira") is dropped. A quoted word in the middle of a line is not the line: then all of it is the speech
    private static string Inside(string text, char open, char close, char inOpen, char inClose)
    {
        var at = text.IndexOf(open);
        if (at >= 0 && (at == 0 || text[..at].TrimEnd().EndsWith(':')))
        {
            var depth = 0;
            for (var i = at; i < text.Length; i++)
            {
                if (text[i] == open || text[i] == inOpen) depth++;
                else if ((text[i] == close || text[i] == inClose) && --depth == 0) return text[(at + 1)..i];
            }
            return text[(at + 1)..];
        }
        return text.Replace(open, inOpen).Replace(close, inClose);
    }
}
