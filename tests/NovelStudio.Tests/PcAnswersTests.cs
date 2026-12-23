using NovelStudio.Studio;

namespace NovelStudio.Tests;

/// <summary>The answers of the translation on the PC, cleaned by code, and its batches. Invented lines only.</summary>
public sealed class PcAnswersTests
{
    [Theory]
    [InlineData("「来て」", "\"Komm!\"", "„Komm!“")]
    [InlineData("「来て」", "\"Komm!\", sagte Mira.", "„Komm!“")]
    [InlineData("「来て」", "„Komm“, rief sie leise.", "„Komm“")]
    [InlineData("「来て」", "»Komm jetzt.« sagte Mira.", "„Komm jetzt.“")]
    [InlineData("「来て」", "Komm her.", "„Komm her.“")]
    [InlineData("「来て」", "Mira sagte: \"Komm,\"", "„Komm“")]
    [InlineData("「来て」", "Er nennt das \"Glück\" und geht.", "„Er nennt das ‚Glück‘ und geht.“")]
    [InlineData("「彼は「待て」と言った」", "\"Er rief \"Warte\" und ging.\"", "„Er rief ‚Warte‘ und ging.“")]
    [InlineData("『来るのか』", "\"Kommt er wohl?\", dachte sie.", "‚Kommt er wohl?‘")]
    [InlineData("『来るのか』", "'Kommt er wieder?'", "‚Kommt er wieder?‘")]
    [InlineData("『来るのか』", "'Ist's wahr?', dachte sie.", "‚Ist's wahr?‘")]
    [InlineData("「来て」", "‚Komm jetzt.‘", "„Komm jetzt.“")]
    [InlineData("「来て」", "'s ist gut.", "„'s ist gut.“")]
    [InlineData("「来て」とミラは言った。「今すぐ」", "\"Komm\", sagte Mira. \"Jetzt.\"", "„Komm“, sagte Mira. „Jetzt.“")]
    [InlineData("カエルは叫んだ。「待って！」", "Kael rief: \"Warte!\"", "Kael rief: „Warte!“")]
    [InlineData("朝は灰色だった。", "  Der Morgen\twar grau.  ", "Der Morgen war grau.")]
    [InlineData("それが君の「道」だ。", "Das ist dein \"Weg\".", "Das ist dein „Weg“.")]
    public void Marks_become_those_of_the_story(string source, string answer, string expected) => Assert.Equal(expected, PcAnswers.Line(source, answer, "de"));

    [Theory]
    [InlineData("「来て」", "\"Come!\", said Mira.", "“Come!”")]
    [InlineData("『来るのか』", "\"Will he come?\"", "‘Will he come?’")]
    [InlineData("彼は「来る」と言った。", "He said: \"He's coming.\"", "He said: “He's coming.”")]
    public void An_English_story_gets_English_marks(string source, string answer, string expected) => Assert.Equal(expected, PcAnswers.Line(source, answer, "en"));

    [Theory]
    [InlineData("朝だ。", "")]
    [InlineData("朝だ。", "朝だ。")]
    [InlineData("朝だ。", "Es ist ミra.")]
    [InlineData("朝だ。", "—")]
    [InlineData("「来て」", "\"\"")]
    [InlineData("朝だ。", "좋은 아침")]
    public void An_answer_that_cannot_be_kept_is_none(string source, string answer) => Assert.Null(PcAnswers.Line(source, answer, "de"));

    [Fact]
    public void A_title_has_no_marks_no_full_stop_and_is_short()
    {
        Assert.Equal("Die graue Brücke", PcAnswers.Title("„Die graue Brücke.“"));
        Assert.Equal(60, PcAnswers.Title(new string('a', 90))!.Length);
        Assert.Null(PcAnswers.Title("灰色の橋"));
    }

    [Fact]
    public void Small_batches_of_whole_lines()
    {
        Assert.Equal([18, 18, 4], PcAnswers.Batches([.. Enumerable.Range(1, 40).Select(i => (i, "朝だ。"))]).Select(b => b.Count));
        Assert.Equal([2, 1], PcAnswers.Batches([.. Enumerable.Range(1, 3).Select(i => (i, new string('あ', 700)))]).Select(b => b.Count));
        Assert.Single(PcAnswers.Batches([(1, new string('あ', 9000))]));
    }
}
