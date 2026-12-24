using System.Security.Cryptography;
using System.Text;

namespace NovelStudio.Studio;

/// <summary>A calm clip the worker made, as the choice needs it.</summary>
public sealed record ClipResult(int Seed, double Seconds, double Pitch, bool Cut, double Words);

/// <summary>What happens to a mood of a figure: a clip speaks it, another round of clips is made, or the calm clip stands in.</summary>
public enum MoodStep { Clip, Round, Calm }

/// <param name="Seed">The chosen clip; only with <see cref="MoodStep.Clip"/>.</param>
public sealed record MoodChoice(MoodStep Step, int Seed = 0);

/// <summary>Voice descriptions, clip sentences, the choice of the calm clip and the hashes of everything that is made (PIPELINE "4. Voices", "5. Speak", "6. Mix"). Pure code.</summary>
public static class Voices
{
    /// <summary>The version of what makes the sounds: a new one makes every sound again.</summary>
    public const string Engine = "qwen3-tts-1";

    public const int SeedCount = 4, LinesPerTask = 5;

    public const string NarratorName = "Narrator";

    // each clip of a mood is invented anew: three at a time, three times at most, so a figure costs no more than nine clips a mood
    public const int MoodRounds = 3, MoodSeedsPerRound = 3, MoodClips = MoodRounds * MoodSeedsPerRound;

    // a mood clip is the same person only near the pitch of the calm voice: a feeling may raise it by half or lower it by about a third (105 Hz calm and 360 Hz angry is another person)
    public const double MoodLowest = 0.7, MoodHighest = 1.5;

    // after the last round a little more is taken, rather than losing the mood
    public const double LastLowest = 0.6, LastHighest = 1.7;

    // the wordings were picked by ear; the pitches of the choice below fit them
    public static string NarratorVoice(string language) => "A middle-aged male audiobook narrator. Warm, clear baritone voice, measured pace, precise articulation. " + Native(language);

    private static string Native(string language) => language == "en" ? "Speaking native English." : "Speaking native German.";

    /// <summary>
    /// A fixed sentence of strong words from what the AI said about the figure, and the language of the story. Of the AI's words "not ..." is left out (it did not help in the tests),
    /// and so are words about pitch and age, which the sentence already says.
    /// </summary>
    public static string Describe(string sex, string age, string words, string language)
    {
        var who = (age, sex) switch
        {
            ("child", "male") => "A young boy, about 8 years old, high, bright, small voice.",
            ("child", "female") => "A young girl, about 8 years old, high, bright, small voice.",
            ("child", _) => "A child, about 8 years old, high, bright, small voice.",
            ("teen", "male") => "A teenage boy, about 16 years old, young, light voice.",
            ("teen", "female") => "A young woman of seventeen, natural conversational tone, medium pitch, down to earth, understated, realistic acting.",
            ("old", "male") => "A very old man, about 85 years old, deep, rough, creaky voice.",
            ("old", "female") => "An 80-year-old woman who smoked for decades: gravelly low alto, wobbling unsteady pitch, wheezy breath, words drawn out, pausing to catch her breath.",
            ("adult", "male") => "An adult man, about 35 years old, deep, firm voice.",
            ("adult", "female") => "An adult woman, about 35 years old, clear, bright voice.",
            (_, "male") => "A man with a deep, firm voice.",
            (_, "female") => "A woman with a clear, bright voice.",
            _ => "An adult with a clear voice of medium pitch.",
        };
        var extra = string.Join(", ", words.Split([',', '.', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Extra).Where(c => c.Length > 0));
        return extra.Length == 0 ? $"{who} {Native(language)}" : $"{who} {extra}. {Native(language)}";
    }

    private static readonly HashSet<string> Negations = new(["not", "no", "never"], StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> PitchAndAge = new(["deep", "low", "high", "high-pitched", "low-pitched", "deep-voiced", "squeaky", "shrill", "pitch", "pitched", "old", "young", "youthful", "elderly", "childlike"], StringComparer.OrdinalIgnoreCase);

    // what says nothing by itself once the word it belonged to is gone
    private static readonly HashSet<string> Filler = new(["very", "slightly", "quite", "rather", "somewhat", "medium", "a", "an", "bit", "and", "of", "with", "voice", "tone", "sounding"], StringComparer.OrdinalIgnoreCase);

    private static string Extra(string clause)
    {
        var words = clause.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(Negations.Contains)) return "";
        var kept = words.Where(w => !PitchAndAge.Contains(w)).ToList();
        if (kept.Count < words.Length)
        {
            if (kept.All(Filler.Contains)) return "";
            while (kept.Count > 0 && kept[^1] is "and" or "very" or "a" or "with") kept.RemoveAt(kept.Count - 1);
            while (kept.Count > 0 && kept[0] is "and") kept.RemoveAt(0);
        }
        return string.Join(' ', kept);
    }

    public static string ClipText(string language, string mood) => language == "en"
        ? mood switch
        {
            "glad" => "What a wonderful day, I am so happy that you are finally here!",
            "sad" => "I had hoped it would end differently, but now it is over.",
            "angry" => "That is enough! I have told you a hundred times to leave it alone!",
            "afraid" => "Did you hear that? Something is out there, please stay with me.",
            "whisper" => "Be quiet now, nobody may hear what I am about to tell you.",
            _ => "The morning was still, and a thin mist lay over the fields beyond the village.",
        }
        : mood switch
        {
            "glad" => "Was für ein herrlicher Tag, ich freue mich so, dass du endlich da bist!",
            "sad" => "Ich hatte gehofft, es würde anders enden, aber nun ist es vorbei.",
            "angry" => "Jetzt reicht es! Hundertmal habe ich dir gesagt, du sollst das lassen!",
            "afraid" => "Hast du das gehört? Da draußen ist etwas, bitte bleib bei mir.",
            "whisper" => "Sei jetzt leise, niemand darf hören, was ich dir erzähle.",
            _ => "Der Morgen war still, und über den Feldern hinter dem Dorf lag ein dünner Nebel.",
        };

    /// <summary>The seeds of a calm clip: the same for the same figure and description, so a run again makes nothing twice.</summary>
    public static int[] Seeds(Guid figure, string voice)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(figure.ToString("N") + "\n" + voice));
        return [.. Enumerable.Range(0, SeedCount).Select(i => (int)(BitConverter.ToUInt32(bytes, i * 4) % 1_000_000) + 1)];
    }

    /// <summary>
    /// The seeds of one round (1 to <see cref="MoodRounds"/>) of a mood clip, the same every time and all different. Round 1 begins with the chosen seed of the figure; no other is a seed of a calm clip.
    /// </summary>
    public static int[] MoodSeeds(Guid figure, string voice, int chosen, string mood, int round)
    {
        var taken = new HashSet<int>(Seeds(figure, voice)) { chosen };
        var made = new List<int>();
        for (var i = 0; made.Count < round * MoodSeedsPerRound - 1; i++)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(figure.ToString("N") + "\n" + voice + "\n" + mood + "\n" + i));
            var seed = (int)(BitConverter.ToUInt32(bytes, 0) % 1_000_000) + 1;
            if (taken.Add(seed)) made.Add(seed);
        }
        made.Insert(0, chosen);
        return [.. made.Skip((round - 1) * MoodSeedsPerRound).Take(MoodSeedsPerRound)];
    }

    /// <summary>
    /// The clip of a mood, out of the clips made so far: whole, right, of plausible length and near the pitch of the calm clip, the closest one. Without one another round is made; after the last round a clip a little
    /// further off will do, and else the calm clip speaks this mood: the same person matters more than the mood.
    /// </summary>
    /// <param name="calmPitch">The pitch of the chosen calm clip; 0 when it could not be measured, then pitch says nothing.</param>
    public static MoodChoice ChooseMood(IReadOnlyList<ClipResult> clips, double calmPitch, string text, string mood)
    {
        double Off(ClipResult c) => calmPitch > 0 ? Math.Abs(c.Pitch - calmPitch) : 0;
        bool Near(ClipResult c, double lowest, double highest) =>
            calmPitch <= 0 || (mood == "whisper" && c.Pitch <= 0) || (c.Pitch >= calmPitch * lowest && c.Pitch <= calmPitch * highest);
        IEnumerable<ClipResult> Usable(double lowest, double highest) => clips.Where(c => !c.Cut && c.Words >= 0.9 && Near(c, lowest, highest));

        var passing = Usable(MoodLowest, MoodHighest).Where(c => Plausible(c, text)).OrderBy(Off).ThenBy(c => c.Seed).FirstOrDefault();
        if (passing is not null) return new(MoodStep.Clip, passing.Seed);
        if (clips.Count < MoodClips) return new(MoodStep.Round);
        var last = Usable(LastLowest, LastHighest).OrderBy(c => Plausible(c, text) ? 0 : 1).ThenBy(Off).ThenBy(c => c.Seed).FirstOrDefault();
        return last is null ? new(MoodStep.Calm) : new(MoodStep.Clip, last.Seed);
    }

    // about 14 characters a second
    private static bool Plausible(ClipResult clip, string text) => clip.Seconds >= text.Length / 14.0 * 0.5 && clip.Seconds <= text.Length / 14.0 * 2;

    /// <summary>The pitch in Hz that sex and age suggest.</summary>
    public static double Pitch(string sex, string age) => (sex, age) switch
    {
        (_, "child") => 270,
        ("female", "teen") => 210,
        ("male", "teen") => 160,
        ("female", "old") => 165,
        ("male", "old") => 105,
        ("female", _) => 210,
        ("male", _) => 110,
        _ => 165,
    };

    /// <summary>Not cut off, words right, length plausible, then the closest pitch. When none passes, the one with the fewest faults.</summary>
    public static ClipResult Choose(IReadOnlyList<ClipResult> clips, string sex, string age, string text)
    {
        var target = Pitch(sex, age);
        return clips
            .OrderBy(c => c.Cut ? 1 : 0)
            .ThenBy(c => c.Words >= 0.9 ? 0 : 1)
            .ThenBy(c => Plausible(c, text) ? 0 : 1)
            .ThenByDescending(c => c.Words >= 0.9 ? 1 : c.Words)
            .ThenBy(c => Math.Abs(c.Pitch - target))
            .ThenBy(c => c.Seed)
            .First();
    }

    /// <summary>The hash of everything that made a sound: the parts are written with their length, so no two lists give the same bytes.</summary>
    public static string Hash(params string[] parts)
    {
        var all = new StringBuilder();
        foreach (var part in parts) all.Append(part.Length).Append(':').Append(part);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString())));
    }

    public static string ClipHash(string language, string voice, string mood, int seed) => Hash("clip", Engine, language, voice, mood, ClipText(language, mood), seed.ToString());

    // ten apart: the worker takes the seeds after it for its own tries, so "again" is never one of them
    public static int LineSeed(int roll) => 1000 + 10 * roll;

    public static string SoundHash(string language, string text, string clip, int roll) => Hash("line", Engine, language, text, clip, LineSeed(roll).ToString());

    /// <summary>The pause after a piece in ms: 250 within a paragraph, 550 between paragraphs, 1400 at a break, none after the last.</summary>
    public static int Pause(Piece piece, Piece? next) => next is null ? 0 : piece.BreakAfter ? 1400 : next.Paragraph == piece.Paragraph ? 250 : 550;
}
