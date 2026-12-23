using NovelStudio.Studio;

namespace NovelStudio.Tests;

/// <summary>The rules for speakers, the check of AI answers and the choice and hashes of voices (PIPELINE 3 to 6).</summary>
public sealed class StudioLogicTests
{
    [Fact]
    public void The_time_left_comes_from_the_pace_of_the_latest_run()
    {
        var now = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset At(int seconds) => now.AddSeconds(seconds);
        Assert.Null(Speaking.Left([], 10));
        // one step says nothing about the pace yet
        Assert.Null(Speaking.Left([At(0), At(0), At(0)], 10));
        // two sentences in 60 seconds, ten are open
        Assert.Equal(300, Speaking.Left([At(0), At(0), At(-60), At(-60), At(-60)], 10));
        Assert.Null(Speaking.Left([At(0), At(-60)], 0));
        // what was made before a long pause does not count
        Assert.Equal(100, Speaking.Left([At(0), At(-20), At(-5000), At(-9000)], 5));
    }

    private static readonly (int, string, IReadOnlyList<string>)[] Figures = [(0, "Narrator", []), (1, "Mira", ["die Heilerin"]), (2, "Kael", [])];

    private static Dictionary<int, int> Rules(string text) =>
        SpeakerRules.Speakers([.. Splitter.Split(text).Select(p => new RulePiece(p.Number, p.Kind, p.Paragraph, p.Text))], Figures);

    [Theory]
    [InlineData("„Komm“, sagte Mira.", 1, 1)]
    [InlineData("Mira rief: „Komm!“", 2, 1)]
    [InlineData("„Komm“, sagte die Heilerin leise.", 1, 1)]
    [InlineData("\"Come\", Kael said.", 1, 2)]
    [InlineData("\"Come,\" said Mira.", 1, 1)]
    public void A_name_beside_a_verb_of_speaking_is_the_speaker(string text, int piece, int figure) => Assert.Equal(figure, Rules(text)[piece]);

    [Theory]
    [InlineData("„Komm“, fragte sie.")]                         // a pronoun is none
    [InlineData("„Komm.“ Er wusste, dass Mira nichts sagte.")]
    [InlineData("Mira sah ihn an.\n„Komm.“")]                    // another paragraph
    public void Without_a_named_tag_there_is_no_speaker(string text) => Assert.Empty(Rules(text));

    [Theory]
    [InlineData("„Wo ist er?“ Er fragte Kael nach dem Weg.")]
    [InlineData("Er fragte Kael: „Wo ist er?“")]
    [InlineData("Der Mann antwortete Mira: „Nein.“")]
    [InlineData("Zu Mira sagte er: „Nein.“")]
    [InlineData("„Nein.“ Mira fragte er nicht.")]
    [InlineData("Mira rief Kael: „Komm!“")]
    [InlineData("He asked Kael: \"Where?\"")]
    public void The_person_spoken_to_is_not_taken_for_the_speaker(string text) => Assert.Empty(Rules(text));

    [Theory]
    [InlineData("Dann sagte Mira: „Komm.“")]
    [InlineData("„Komm.“ Plötzlich rief Mira.")]
    [InlineData("Die Heilerin rief: „Komm.“")]
    public void An_adverb_or_article_before_the_tag_keeps_it(string text) => Assert.Equal(1, Assert.Single(Rules(text)).Value);

    [Fact]
    public void The_question_about_speakers_shows_other_names_paragraphs_and_scene_breaks()
    {
        List<Figure> figures = [new(Guid.NewGuid(), 0, "Narrator", [], "unknown", "unknown", "", "", null), new(Guid.NewGuid(), 1, "Wenke", ["die Alte"], "female", "old", "ferry woman", "", null)];
        List<Piece> pieces = [.. Splitter.Split("„Komm.“ „Jetzt.“\n„Nein.“\n***\n„Doch.“").Select(p =>
            new Piece(Guid.NewGuid(), p.Number, p.Kind, p.Paragraph, p.BreakAfter, p.Text, null, "calm", false, false, null, false, false, false, 0, null))];
        var question = LabelJob.Prompt(figures, pieces, pieces, 0);
        Assert.Contains("1 Wenke, also called die Alte (female, old; ferry woman)\n", question);
        Assert.Contains("[1] speech: Komm.\n[2] speech: Jetzt.\n\n[3] speech: Nein.\n\n***\n\n[4] speech: Doch.\n", question);
    }

    [Fact]
    public void A_name_counts_only_as_a_whole_word()
    {
        var answer = AiAnswers.Figures("""{"new":[{"name":"Al"},{"name":"Bo"}]}""", "Der Alte sah Bo an.", new HashSet<int>());
        Assert.Equal("Bo", Assert.Single(answer.New).Name);
    }

    [Fact]
    public void Each_voice_is_described_in_the_wording_picked_by_ear_and_in_the_language_of_the_story()
    {
        Assert.StartsWith("An 80-year-old woman who smoked for decades: gravelly low alto", Voices.Describe("female", "old", "", "de"));
        Assert.EndsWith("Speaking native German.", Voices.Describe("female", "old", "", "de"));
        Assert.Equal("A young woman of seventeen, natural conversational tone, medium pitch, down to earth, understated, realistic acting. Speaking native English.", Voices.Describe("female", "teen", "", "en"));
        Assert.StartsWith("A middle-aged male audiobook narrator.", Voices.NarratorVoice("de"));
        Assert.Equal((165.0, 210.0, 110.0), (Voices.Pitch("female", "old"), Voices.Pitch("female", "teen"), Voices.Pitch("male", "adult")));
    }

    [Fact]
    public void Words_of_the_AI_about_pitch_and_age_do_not_contradict_the_sentence()
    {
        var child = Voices.Describe("male", "child", "deep, warm, very high-pitched, old and tired", "de");
        Assert.EndsWith("small voice. warm, tired. Speaking native German.", child);
        Assert.EndsWith("realistic acting. cheerful. Speaking native German.", Voices.Describe("female", "teen", "squeaky, high pitched voice, cheerful", "de"));
    }

    [Fact]
    public void Two_speeches_in_one_paragraph_get_their_own_tags()
    {
        var found = Rules("„Ja“, sagte Mira. Kael rief: „Nein!“");
        Assert.Equal((1, 2), (found[1], found[3]));
    }

    [Fact]
    public void A_label_answer_keeps_only_what_is_asked_known_and_once()
    {
        var asked = new HashSet<int> { 1, 2, 3, 4, 5 };
        var found = AiAnswers.Labels("""
            Here: ```[[1,1,"glad",true],[2,1,"calm",true],[2,2,"calm",true],[3,9,"calm",true],[4,1,"furious",true],[99,1,"calm",true],[5,2,"calm"]]```
            """, asked, new HashSet<int> { 0, 1, 2 });
        Assert.Equal([1], found.Keys);                        // 2 twice, 3 unknown figure, 4 unknown mood, 5 short, 99 not asked
        Assert.Empty(AiAnswers.Labels("I cannot do that.", asked, new HashSet<int> { 1 }));
        Assert.Empty(AiAnswers.Labels("[[1,1,", asked, new HashSet<int> { 1 }));
    }

    [Fact]
    public void A_figure_whose_names_are_not_in_the_text_is_dropped()
    {
        var answer = AiAnswers.Figures("""
            {"new":[{"name":"Mira","aliases":["die Heilerin","Zorro"],"sex":"female","age":"young","voice":"soft"},{"name":"Niemand"}],"aliases":[{"figure":2,"names":["der Schmied","Unbekannt"]},{"figure":7,"names":["Mira"]}]}
            """, "Mira, die Heilerin, traf den Schmied: der Schmied.", new HashSet<int> { 0, 2 });
        var mira = Assert.Single(answer.New);
        Assert.Equal(("Mira", "female", "unknown"), (mira.Name, mira.Sex, mira.Age));
        Assert.Equal(["die Heilerin"], mira.Aliases);
        Assert.Equal(["der Schmied"], Assert.Single(answer.Other).Names);
        Assert.Empty(AiAnswers.Figures("junk", "Mira", new HashSet<int>()).New);
    }

    [Fact]
    public void The_voice_sentence_leaves_out_what_a_voice_is_not() =>
        Assert.EndsWith("catch her breath. warm, slow. Speaking native German.", Voices.Describe("female", "old", "warm, not high-pitched, slow", "de"));

    [Fact]
    public void The_clip_is_whole_right_and_plausible_then_the_closest_pitch()
    {
        var text = Voices.ClipText("de", "calm");
        var fit = text.Length / 14.0;
        ClipResult[] clips =
        [
            new(1, fit, 115, true, 1),          // cut off, though the pitch fits
            new(2, fit, 115, false, 0.5),       // words wrong
            new(3, fit * 5, 116, false, 1),     // far too long
            new(4, fit, 170, false, 1),
            new(5, fit, 130, false, 0.95),
        ];
        Assert.Equal(5, Voices.Choose(clips, "male", "adult", text).Seed);
        Assert.Equal(4, Voices.Choose(clips, "female", "old", text).Seed);
        Assert.Equal(2, Voices.Choose(clips[..2], "male", "adult", text).Seed);        // none passes: not cut wins
    }

    [Fact]
    public void A_sound_is_known_by_everything_that_made_it()
    {
        var clip = Voices.ClipHash("de", "voice", "calm", 1);
        var sound = Voices.SoundHash("de", "Komm.", clip, 0);
        Assert.Equal(sound, Voices.SoundHash("de", "Komm.", clip, 0));
        Assert.All([Voices.SoundHash("de", "Komm!", clip, 0), Voices.SoundHash("de", "Komm.", Voices.ClipHash("de", "voice", "sad", 1), 0), Voices.SoundHash("de", "Komm.", clip, 1),
            Voices.SoundHash("en", "Komm.", clip, 0)], other => Assert.NotEqual(sound, other));
        Assert.NotEqual(clip, Voices.ClipHash("de", "voice2", "calm", 1));
        Assert.Equal(Voices.Seeds(Guid.Empty, "a"), Voices.Seeds(Guid.Empty, "a"));
        Assert.Equal(4, Voices.Seeds(Guid.Empty, "a").Distinct().Count());
    }

    [Fact]
    public void Pauses_follow_paragraphs_and_breaks()
    {
        static Piece P(int paragraph, bool brk = false) => new(Guid.Empty, 1, "narration", paragraph, brk, "x", null, "calm", true, false, null, false, false, false, 0, null);
        Assert.Equal((250, 550, 1400, 0), (Voices.Pause(P(1), P(1)), Voices.Pause(P(1), P(2)), Voices.Pause(P(1, true), P(2)), Voices.Pause(P(1, true), null)));
    }

    [Fact]
    public void The_three_steps_of_the_setup_say_which_run_and_which_are_done()
    {
        static string Of(params long[] parts) => string.Join(" ", SetupProgress.Of(parts, null, null, null).Select(s => s.State));
        Assert.Equal("Now Ahead Ahead", Of(0, 30, 0, 47, 0, 100));
        Assert.Equal("Now Ahead Now", Of(3, 30, 0, 47, 10, 100));        // the voices load while the parts do
        Assert.Equal("Done Now Now", Of(30, 30, 0, 47, 10, 100));         // between two steps the next one is at work
        Assert.Equal("Done Done Done", Of(30, 30, 47, 47, 100, 100));

        // a program of an older version names one step
        var old = SetupProgress.Of(null, "models", 42, 100);
        Assert.Equal((StepState.Done, StepState.Now, 42L, 100L), (old[0].State, old[2].State, old[2].Done!.Value, old[2].Total!.Value));
        Assert.Equal(StepState.Now, SetupProgress.Of(null, "python", null, null)[0].State);
    }
}
