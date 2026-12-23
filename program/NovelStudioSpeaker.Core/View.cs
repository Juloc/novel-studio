namespace NovelStudio.Speaker;

public enum ViewKind { Starting, Address, Start, Browser, Folder, Setup, Ready, Speaking, Waiting, Game, Paused, Offline, Problem, Moving }

public enum Glyph { Headphones, Download, Check, Microphone, Link, Globe, Pause, Clock, CloudOff, Warning, Disk, Screen, Folder }

public enum ViewAction { None, SubmitAddress, Connect, Cancel, Pause, Resume, Open, Retry, UseFolder, GoOnAnyway }

/// <summary>The chapter being spoken; <see cref="Minutes"/> is absent while the pace is not known. Another person's chapter is not <see cref="Own"/> and has no names and no text.</summary>
public sealed record Speaking(string Novel, string Chapter, int Done, int Total, int? Minutes)
{
    public bool Own { get; init; } = true;
    /// <summary><c>translating</c>, <c>voices</c>, <c>speaking</c> or <c>mixing</c>; while translating <see cref="Done"/> and <see cref="Total"/> count lines.</summary>
    public string Step { get; init; } = "speaking";
    public bool Translating => Step == "translating";
    /// <summary>The PC translates or translated this chapter: the steps start with it.</summary>
    public bool Translation { get; init; }
    public int VoicesDone { get; init; }
    public int VoicesTotal { get; init; }
    public string? Figure { get; init; }
    public string? Text { get; init; }
    public int? Number { get; init; }
    public int Percent => Total > 0 ? (int)(100L * Math.Clamp(Done, 0, Total) / Total) : 0;
}

/// <summary>What the working window shows beside its state: what is spoken, what comes next, the switches and the folder.</summary>
public sealed record Work(Speaking? Chapter, IReadOnlyList<NowChapter> Next, string Folder, long? Bytes, bool Games, bool Autostart, string Notice = "")
{
    /// <summary>A voice model is being loaded.</summary>
    public bool Loading { get; init; }
    /// <summary>What the worker does that takes long, in plain words; empty else.</summary>
    public string Hint { get; init; } = "";

    // the list is compared by its content, so an unchanged answer redraws nothing
    public bool Equals(Work? other) => other is not null && Chapter == other.Chapter && Next.SequenceEqual(other.Next) && Folder == other.Folder
        && Bytes == other.Bytes && Games == other.Games && Autostart == other.Autostart && Notice == other.Notice && Loading == other.Loading && Hint == other.Hint;

    public override int GetHashCode() => HashCode.Combine(Chapter, Next.Count, Folder, Bytes, Games, Autostart, Notice);
}

/// <summary>What the window shows; it only draws it. <see cref="Button"/> and <see cref="Action"/> are the main button.</summary>
public sealed record View(ViewKind Kind, Glyph Glyph, string Heading, string Sentence, string Button, ViewAction Action)
{
    public bool AsksAddress => Kind == ViewKind.Address;
    /// <summary>The address of the app: shown before connecting, filled into the field.</summary>
    public string? Address { get; init; }
    public FolderPlan? Plan { get; init; }
    public SetupProgress? Setup { get; init; }
    public Work? Work { get; init; }
    /// <summary>How far a move is, 0 to 1.</summary>
    public double? Fraction { get; init; }

    public static View Of(Texts t, ViewKind kind, string? sentence = null) => kind switch
    {
        ViewKind.Address => new(kind, Glyph.Globe, t.AddressHeading, sentence ?? t.AddressSentence, t.AddressButton, ViewAction.SubmitAddress),
        ViewKind.Start => new(kind, Glyph.Headphones, t.ConnectHeading, sentence ?? t.ConnectSentence, t.ConnectButton, ViewAction.Connect),
        ViewKind.Browser => new(kind, Glyph.Link, t.BrowserHeading, t.BrowserSentence, t.CancelButton, ViewAction.Cancel),
        ViewKind.Folder => new(kind, Glyph.Disk, t.FolderHeading, sentence ?? t.FolderSentence, t.SetUpButton, ViewAction.UseFolder),
        ViewKind.Setup => new(kind, Glyph.Download, t.SetupHeading, sentence ?? t.SetupSentence, t.PauseButton, ViewAction.Pause),
        ViewKind.Ready => new(kind, Glyph.Check, t.ReadyHeading, t.ReadySentence, t.OpenButton, ViewAction.Open),
        ViewKind.Speaking => new(kind, Glyph.Microphone, t.SpeakingHeading, t.SpeakingSentence, t.PauseButton, ViewAction.Pause),
        ViewKind.Waiting => new(kind, Glyph.Clock, t.WaitingHeading, t.WaitingSentence, t.PauseButton, ViewAction.Pause),
        ViewKind.Game => new(kind, Glyph.Screen, t.GameHeading, t.GameSentence, t.GameButton, ViewAction.GoOnAnyway),
        ViewKind.Paused => new(kind, Glyph.Pause, t.PausedHeading, sentence ?? t.PausedSentence, t.ResumeButton, ViewAction.Resume),
        ViewKind.Offline => new(kind, Glyph.CloudOff, t.OfflineHeading, t.OfflineSentence, t.RetryButton, ViewAction.Retry),
        ViewKind.Moving => new(kind, Glyph.Folder, t.MovingHeading, sentence ?? t.MovingSentence, "", ViewAction.None),
        _ => new(ViewKind.Starting, Glyph.Headphones, t.StartingHeading, t.StartingSentence, t.OpenButton, ViewAction.Open),
    };

    public static View DriveGone(Texts t, string letter) => new(ViewKind.Problem, Glyph.Disk, t.DriveGoneHeading, t.DriveGoneSentence(letter), t.RetryButton, ViewAction.Retry);

    public static View Problem(Texts t, string code, bool runtimeMissing = false, string drive = "C:")
    {
        var (heading, sentence) = t.Problem(code, runtimeMissing, drive);
        return new(ViewKind.Problem, Glyph.Warning, heading, sentence, t.RetryButton, ViewAction.Retry);
    }
}
