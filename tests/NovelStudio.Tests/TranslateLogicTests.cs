using NovelStudio.Studio;

namespace NovelStudio.Tests;

/// <summary>Which language a text is in, the question of the translation and the check of its answer. Invented text only.</summary>
public sealed class TranslateLogicTests
{
    [Theory]
    [InlineData("朝は灰色だった。「来て」とミラは言った。「今すぐ」カエルは叫んだ。", "ja")]
    [InlineData("那天早上天色灰暗，河水静静地流过古老的石桥。她说现在就来。", "zh")]
    [InlineData("그날 아침은 잿빛이었고 강물은 오래된 다리 아래로 조용히 흘렀다.", "ko")]
    [InlineData("Der Morgen war grau, und der Fluss lag still unter der alten Brücke. Sie sagte nicht, dass er kommen wird.", "de")]
    [InlineData("Der Meister ミラ sah auf den Fluss und sagte nicht ein Wort, weil er auf sie wartete, die ihm den Brief von カエル bringen sollte.", "de")]
    [InlineData("The morning was grey and the river lay still. He said that she would not come to the old bridge with him.", "en")]
    [InlineData("Komm jetzt!", null)]
    [InlineData("はい。", null)]
    [InlineData("*** 12 ***", null)]
    public void The_language_of_a_text_is_said_only_when_it_is_clear(string text, string? language) => Assert.Equal(language, SourceLanguage.Of(text));

    [Fact]
    public void Empty_lines_and_break_lines_are_not_asked_and_the_prompt_keeps_the_line_numbers()
    {
        var lines = TranslateJob.Lines("題\n\n朝だ。\n***\n「……」\n行こう。");
        Assert.Equal([1, 3, 6], lines.Select(l => l.Number));
        var prompt = TranslateJob.Prompt([], ["Der Morgen war grau."], [.. lines.Skip(1)], [AiAnswers.ChapterTitle]);
        Assert.Contains("[3] 朝だ。\n[6] 行こう。\n", prompt);
        Assert.DoesNotContain("[1]", prompt);
        Assert.Contains("line 0 (title of the chapter)", prompt);
        Assert.Contains("Der Morgen war grau.", prompt);
    }

    [Fact]
    public void Lines_go_in_batches_of_whole_lines()
    {
        var lines = Enumerable.Range(1, 5).Select(i => (i, new string('あ', 1000))).ToList();
        Assert.Equal([2, 2, 1], TranslateJob.Batches(lines).Select(b => b.Count));
        Assert.Single(TranslateJob.Batches([(1, new string('あ', 9000))]));
    }

    [Fact]
    public void Only_asked_lines_that_are_translated_once_get_through()
    {
        var asked = new HashSet<int> { 0, 1, 2, 3, 4, 5 };
        var answer = """Here: [[0,"A title"],[1,"„Komm“,\nsagte sie."],[2,""],[3,"Noch 来て"],[4,"Ja."],[4,"Nein."],[9,"not asked"],["5","x"]]""";
        var found = AiAnswers.Translation(answer, asked);
        Assert.Equal([0, 1], found.Keys.Order());
        Assert.Equal("„Komm“, sagte sie.", found[1]);
        Assert.Equal(AiAnswers.LongestTitle, AiAnswers.Translation($"[[0,\"{new string('a', 90)}\"]]", asked)[0].Length);
        Assert.Empty(AiAnswers.Translation("sorry", asked));
    }
}
