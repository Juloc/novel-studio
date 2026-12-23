namespace NovelStudio.Speaker;

public enum ViewKind { Starting, Address, Start, Browser, Setup, Ready, Speaking, Waiting, Paused, Offline, Problem }

public enum Glyph { Headphones, Download, Check, Microphone, Link, Globe, Pause, Clock, CloudOff, Warning }

public enum ViewAction { None, SubmitAddress, Connect, Cancel, Pause, Resume, Open, Retry }

/// <summary>What the window shows: one sign, one heading, one sentence, a bar or none, one button. The window only draws it.</summary>
public sealed record View(ViewKind Kind, Glyph Glyph, string Heading, string Sentence, string Button, ViewAction Action, double? Progress = null, bool AsksAddress = false)
{
    public static View Of(Texts t, ViewKind kind, double? progress = null, string? sentence = null) => kind switch
    {
        ViewKind.Address => new(kind, Glyph.Globe, t.AddressHeading, sentence ?? t.AddressSentence, t.AddressButton, ViewAction.SubmitAddress, AsksAddress: true),
        ViewKind.Start => new(kind, Glyph.Headphones, t.ConnectHeading, sentence ?? t.ConnectSentence, t.ConnectButton, ViewAction.Connect),
        ViewKind.Browser => new(kind, Glyph.Link, t.BrowserHeading, t.BrowserSentence, t.CancelButton, ViewAction.Cancel),
        ViewKind.Setup => new(kind, Glyph.Download, t.SetupHeading, sentence ?? t.CheckSentence, t.PauseButton, ViewAction.Pause, progress ?? 0),
        ViewKind.Ready => new(kind, Glyph.Check, t.ReadyHeading, t.ReadySentence, t.OpenButton, ViewAction.Open),
        // the worker says that it speaks, not how far it is: the bar moves without a number
        ViewKind.Speaking => new(kind, Glyph.Microphone, t.SpeakingHeading, t.SpeakingSentence, t.PauseButton, ViewAction.Pause, -1),
        ViewKind.Waiting => new(kind, Glyph.Clock, t.WaitingHeading, t.WaitingSentence, t.PauseButton, ViewAction.Pause),
        ViewKind.Paused => new(kind, Glyph.Pause, t.PausedHeading, t.PausedSentence, t.ResumeButton, ViewAction.Resume, progress),
        ViewKind.Offline => new(kind, Glyph.CloudOff, t.OfflineHeading, t.OfflineSentence, t.RetryButton, ViewAction.Retry),
        _ => new(ViewKind.Starting, Glyph.Headphones, t.StartingHeading, t.StartingSentence, t.OpenButton, ViewAction.Open),
    };

    public static View Problem(Texts t, string code, bool runtimeMissing = false)
    {
        var (heading, sentence) = t.Problem(code, runtimeMissing);
        return new(ViewKind.Problem, Glyph.Warning, heading, sentence, t.RetryButton, ViewAction.Retry);
    }
}
