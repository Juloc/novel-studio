namespace NovelStudio.Studio;

/// <summary>The fixed words of the studio (docs/PIPELINE.md).</summary>
public static class Words
{
    public const string Narration = "narration", Speech = "speech", Thought = "thought";

    public const string Calm = "calm";
    public static readonly string[] Moods = [Calm, "glad", "sad", "angry", "afraid", "whisper"];

    public static readonly string[] Languages = ["de", "en"];

    public const string Translate = "translate", Clip = "clip", Speak = "speak", Mix = "mix";
    public static readonly string[] TaskKinds = [Translate, Clip, Speak, Mix];

    public const string Translating = "translating", Splitting = "splitting", Figures = "figures", Checking = "checking", Labelling = "labelling", Voices = "voices", Speaking = "speaking", Mixing = "mixing", Done = "done", Failed = "failed";

    /// <summary>The person's setting "wait at new figures"; nothing stored means yes.</summary>
    public const string WaitSetting = "figures_wait";

    /// <summary>The person's setting "translate with"; nothing stored means the PC. The same two words stand in <c>chapters.translate_by</c>.</summary>
    public const string TranslateSetting = "translate_with";
    public const string ByPc = "pc", ByClaude = "claude";

    public const string AiPending = "pending", AiDone = "done", AiOff = "off", AiStopped = "stopped";

    public const string ReadPermission = "novel.read", WritePermission = "novel.write", WorkerPermission = "worker.manage";
}

/// <summary>A figure of a story; number 0 is the narrator.</summary>
public sealed record Figure(Guid Id, int Number, string Name, string[] Aliases, string Sex, string Age, string Role, string Voice, int? Seed);

/// <summary>A piece as the code works with it.</summary>
public sealed record Piece(Guid Id, int Number, string Kind, int Paragraph, bool BreakAfter, string Body, Guid? FigureId, string Mood, bool Sure, bool SplitUnsure, Guid? RuleFigure, bool ByPerson, bool AiDone, bool Looked, int Roll, string? Sound);
