using NovelStudio.Studio;

namespace NovelStudio.Tests;

/// <summary>PIPELINE "1. Split" on made-up texts.</summary>
public sealed class SplitterTests
{
    private static readonly string[] Texts =
    [
        "„Komm“, sagte Mira, „jetzt.“",
        "„Komm”, sagte er. “Gleich”, rief sie.",
        "»Hallo«, sagte Kael. «Wer da?», fragte Mira.",
        "\"Nein\", sagte er. 「はい」 und 『いいえ』 standen da.",
        "Er sah sie an. ‚Ob sie kommt?‘ ›Vielleicht.‹ ‹Nie.›",
        "„Sie rief ‚Halt!‘ und lief“, sagte er.",
        "„Er sagte „Nein“ und ging“, meinte sie.",
        "„Offen bis zum Ende.\nDer nächste Absatz.",
        "Kael's Schwert lag da; das war's, sagte er. Don’t stop.",
        "Erste Zeile.\r\n\r\n„Zweite“, sagte Mira.\r\n***\r\nDritte.\r\n---\r\n◇\r\nVierte: »…« und „?“",
        string.Join(" ", Enumerable.Repeat("Der lange Weg führte durch den Wald, vorbei an alten Eichen und kleinen Bächen.", 20)),
        "„" + string.Join(", ", Enumerable.Repeat("und dann noch ein Wort", 40)) + "“",
        new string('a', 700),
        "   \n\n***\n  ",
    ];

    [Fact]
    public void Nothing_is_lost_on_any_text()
    {
        foreach (var text in Texts)
        {
            var at = 0;
            foreach (var piece in Splitter.Split(text))
            {
                Assert.True(piece.Start >= at && piece.Length > 0, text);
                Assert.DoesNotContain(text[at..piece.Start], char.IsLetterOrDigit);
                Assert.True(piece.Length <= Splitter.LongestPiece, text);
                Assert.Equal(piece.Text, string.Join(' ', text.Substring(piece.Start, piece.Length).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
                at = piece.Start + piece.Length;
            }
            Assert.DoesNotContain(text[at..], char.IsLetterOrDigit);
        }
    }

    private static string Show(string text) => string.Join("|", Splitter.Split(text).Select(p => $"{p.Kind[0]}:{p.Text}{(p.Unsure ? "?" : "")}{(p.BreakAfter ? "#" : "")}"));

    [Fact]
    public void Speech_narration_speech() => Assert.Equal("s:Komm|n:sagte Mira,|s:jetzt.", Show("„Komm“, sagte Mira, „jetzt.“"));

    [Fact]
    public void Every_mark_pair_is_speech_and_inner_marks_outside_speech_are_thought()
    {
        foreach (var pair in new[] { "„“", "„”", "“”", "»«", "«»", "\"\"", "「」", "『』" }) Assert.Equal("s:Ja", Show($"{pair[0]}Ja{pair[1]}"));
        foreach (var pair in new[] { "‚‘", "›‹", "‹›" }) Assert.Equal("t:Ja", Show($"{pair[0]}Ja{pair[1]}"));
        Assert.Equal("s:Sie rief ‚Halt!‘ und lief", Show("„Sie rief ‚Halt!‘ und lief“"));
        Assert.Equal("s:Er sagte „Nein“ und ging", Show("„Er sagte „Nein“ und ging“"));
    }

    [Fact]
    public void An_unclosed_mark_ends_with_its_paragraph_and_is_unsure() => Assert.Equal("s:Offen bis hier.?|n:Danach.", Show("„Offen bis hier.\nDanach."));

    [Fact]
    public void Apostrophes_and_dashes_are_no_marks() => Assert.Equal("n:Kael's Schwert, don’t stop|n:– und dann ging er", Show("Kael's Schwert, don’t stop\n– und dann ging er"));

    [Fact]
    public void A_break_line_is_no_piece_but_marks_the_piece_before() => Assert.Equal("n:Eins.#|n:Zwei.", Show("Eins.\r\n* * *\r\nZwei."));

    [Fact]
    public void A_long_piece_is_cut_at_a_sentence_then_a_comma_then_a_space()
    {
        var sentences = Splitter.Split(string.Join(" ", Enumerable.Repeat("Der Weg war weit und niemand kannte ihn.", 20)));
        Assert.All(sentences, p => Assert.EndsWith(".", p.Text));
        var commas = Splitter.Split(string.Join(", ", Enumerable.Repeat("und so weiter", 40)));
        Assert.EndsWith(",", commas[0].Text);
        var words = Splitter.Split(string.Join(" ", Enumerable.Repeat("Wort", 100)));
        Assert.All(words, p => Assert.DoesNotContain("Wor ", p.Text + " "));
    }
}
