using System.Text.RegularExpressions;

namespace NovelStudio.Studio;

/// <summary>A piece as the rules read it.</summary>
public sealed record RulePiece(int Number, string Kind, int Paragraph, string Text);

/// <summary>
/// The speaker a paragraph names itself (PIPELINE "3. Label", 1): a tag of a verb of speaking and a name of a known figure, in the narration after the speech (its first sentence) or before it
/// (its last sentence, ending with a colon or a comma). Only a tag where the name surely is the one who speaks counts: "sagte Mira" with nothing or one plain adverb before the verb
/// ("Er fragte Kael" names who is spoken to), "Mira rief" with nothing, an adverb or an article before the name and no other subject after the verb ("Mira fragte er"). Everything else
/// is no answer: the AI decides. A wrong sure speaker is worse than none. Pure code.
/// </summary>
public static partial class SpeakerRules
{
    private const string Verbs =
        "sagte|sagt|rief|ruft|fragte|fragt|flüsterte|flüstert|antwortete|antwortet|murmelte|murmelt|schrie|schreit|meinte|meint|erwiderte|erwidert|entgegnete|entgegnet|brüllte|brüllt|seufzte|seufzt|hauchte|haucht|knurrte|knurrt|zischte|zischt|stotterte|stottert|erklärte|erklärt|wisperte|wispert|dachte|denkt|bat|bittet|befahl|befiehlt|" +
        "said|says|asked|asks|shouted|shouts|whispered|whispers|answered|answers|muttered|mutters|screamed|screams|replied|replies|yelled|yells|sighed|sighs|growled|growls|hissed|hisses|stammered|stammers|explained|explains|called|calls|thought|thinks|cried|cries|murmured|murmurs|exclaimed|exclaims";

    /// <summary>Piece number to figure number, only for speech and thought whose speaker the paragraph names.</summary>
    public static Dictionary<int, int> Speakers(IReadOnlyList<RulePiece> pieces, IReadOnlyList<(int Number, string Name, IReadOnlyList<string> Aliases)> figures)
    {
        var names = figures.Where(f => f.Number > 0)
            .SelectMany(f => f.Aliases.Prepend(f.Name).Where(n => n.Trim().Length > 0).Select(n => (Name: n.Trim(), f.Number)))
            .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(x => x.Number).Distinct().Count() == 1)          // a name two figures share says nothing
            .ToDictionary(g => g.Key, g => g.First().Number, StringComparer.OrdinalIgnoreCase);
        var found = new Dictionary<int, int>();
        if (names.Count == 0) return found;
        var name = "(?<name>" + string.Join('|', names.Keys.OrderByDescending(n => n.Length).Select(Regex.Escape)) + ")";
        const string Word = @"(?![\p{L}\p{N}])";
        var tag = new Regex(@$"(?<![\p{{L}}\p{{N}}])(?:(?<first>{Verbs})\s+(?:(?:der|die|das|the)\s+)?{name}|{name}\s+(?:{Verbs}))(?![\p{{L}}\p{{N}}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var otherSubject = new Regex(@$"^\s*(?:(?:er|sie|es|ich|du|wir|he|she|it|they|we|you|I)|(?:(?:der|die|das|the)\s+)?(?:{string.Join('|', names.Keys.Select(Regex.Escape))})){Word}",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

        int? Speaker(string sentence, bool onlyOne)
        {
            var matches = tag.Matches(sentence);
            if (matches.Count == 0 || (onlyOne && matches.Count > 1)) return null;          // two tags before a speech: which one belongs to it is not said here
            var match = matches[0];
            var verbFirst = match.Groups["first"].Success;
            var before = sentence[..match.Index].Split([' ', ',', ';', ':', '–', '—', '-'], StringSplitOptions.RemoveEmptyEntries);
            var plain = before.Length == 0 || (before.Length == 1 && (Adverbs.Contains(before[0]) || (!verbFirst && Articles.Contains(before[0]))));
            if (!plain || (!verbFirst && otherSubject.IsMatch(sentence[(match.Index + match.Length)..]))) return null;
            return names[match.Groups["name"].Value];
        }

        for (var i = 0; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            if (piece.Kind == Words.Narration) continue;
            if (Beside(pieces, i + 1, piece.Paragraph) is { } after && Speaker(FirstSentence(after), false) is { } behind)
                found[piece.Number] = behind;
            else if (Beside(pieces, i - 1, piece.Paragraph) is { } before && before.TrimEnd() is { Length: > 0 } lead && lead[^1] is ':' or ',' && Speaker(LastSentence(lead), true) is { } ahead)
                found[piece.Number] = ahead;
        }
        return found;
    }

    private static readonly HashSet<string> Adverbs = new(["dann", "da", "nun", "jetzt", "schließlich", "plötzlich", "leise", "laut", "sofort", "wieder", "endlich", "then", "now", "finally", "suddenly", "softly", "quietly"], StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> Articles = new(["der", "die", "das", "the"], StringComparer.OrdinalIgnoreCase);

    private static string? Beside(IReadOnlyList<RulePiece> pieces, int index, int paragraph) =>
        index >= 0 && index < pieces.Count && pieces[index] is { Kind: Words.Narration } n && n.Paragraph == paragraph ? n.Text : null;

    [GeneratedRegex(@"[.!?…]+")]
    private static partial Regex SentenceEnd();

    private static string FirstSentence(string text) => SentenceEnd().Split(text, 2)[0].Trim();

    private static string LastSentence(string text) => SentenceEnd().Split(text)[^1].Trim();
}
