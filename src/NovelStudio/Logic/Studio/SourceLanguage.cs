using System.Text;

namespace NovelStudio.Studio;

/// <summary>
/// Which language a chapter is written in: <c>de</c>, <c>en</c>, <c>ja</c>, <c>zh</c>, <c>ko</c>, or null when that is not clear (it counts as the story's language, nothing is translated).
/// Pure code: the script of the letters, then the small words every German or English text is full of.
/// </summary>
public static class SourceLanguage
{
    /// <summary>Only the start of a text is looked at, so that a page can ask without reading a whole chapter.</summary>
    public const int Sample = 6000;

    // words one of the two languages uses and the other does not (no "die", "war", "was", "in", "so", "man", "hat")
    private static readonly HashSet<string> German = [.. ("der das und ist nicht ich du er sie es ein eine einen einem dem den mit auf für von zu sich auch aber wie noch nur schon wenn dass als bei nach aus hatte mich dich ihr ihn mir dir "
        + "sagte über vor wir ihre seine kein mehr doch dann").Split(' ')];

    private static readonly HashSet<string> English = [.. ("the and is not you he she it of to with that had his her they but for on as at be this have from said my your him them were would there what when then "
        + "could been into").Split(' ')];

    public static string? Of(string text)
    {
        var sample = text.Length > Sample ? text[..Sample] : text;
        int kana = 0, hangul = 0, han = 0, latin = 0;
        foreach (var c in sample)
        {
            if (IsKana(c)) kana++;
            else if (IsHangul(c)) hangul++;
            else if (IsHan(c)) han++;
            else if (char.IsLetter(c) && c < 'ɐ') latin++;
        }
        var east = kana + hangul + han;
        // a few names in their own script leave a German text German
        if (east >= 10 && east * 100 >= (east + latin) * 30)
        {
            if (hangul >= kana + han) return "ko";
            if (kana * 20 >= east) return "ja";
            return hangul == 0 ? "zh" : null;
        }
        var (words, de, en) = (0, 0, 0);
        var word = new StringBuilder();
        for (var i = 0; i <= sample.Length; i++)
        {
            if (i < sample.Length && char.IsLetter(sample[i])) { word.Append(char.ToLowerInvariant(sample[i])); continue; }
            if (word.Length == 0) continue;
            var w = word.ToString();
            word.Clear();
            words++;
            if (German.Contains(w)) de++;
            if (English.Contains(w)) en++;
        }
        if (de >= 4 && de >= 3 * en && de * 10 >= words) return "de";
        if (en >= 4 && en >= 3 * de && en * 10 >= words) return "en";
        return null;
    }

    /// <summary>True when the text is clearly in another language than <paramref name="language"/>.</summary>
    public static bool Differs(string text, string language) => Of(text) is { } found && found != language;

    /// <summary>Kana, hangul or an ideograph: what a German or English translation may not hold any more.</summary>
    public static bool IsEastAsian(char c) => IsKana(c) || IsHangul(c) || IsHan(c);

    // hiragana and katakana without the middle dot and the long mark, which stand in other texts too
    private static bool IsKana(char c) => c is (>= 'ぁ' and <= 'ゖ') or (>= 'ァ' and <= 'ヺ') or (>= 'ｦ' and <= 'ﾝ');

    private static bool IsHangul(char c) => c is (>= '가' and <= '힣') or (>= 'ᄀ' and <= 'ᇿ');

    private static bool IsHan(char c) => c is (>= '㐀' and <= '䶿') or (>= '一' and <= '鿿');
}
