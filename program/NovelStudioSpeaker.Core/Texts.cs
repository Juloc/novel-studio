using System.Globalization;

namespace NovelStudio.Speaker;

/// <summary>Every word the program says, German and English, in this one place.</summary>
public sealed class Texts(bool german)
{
    public bool German => german;

    private string T(string de, string en) => german ? de : en;

    public static Texts ForSystem() => new(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de");

    public string ConnectHeading => T("Mit Novel Studio verbinden", "Connect to Novel Studio");
    public string ConnectSentence => T("Dieser PC spricht dann deine Hörspiele.", "This PC then speaks your audio plays.");
    public string ConnectButton => T("Verbinden", "Connect");
    public string DeniedSentence => T("Du hast die Verbindung nicht erlaubt. Versuch es noch einmal.", "You did not allow the connection. Try again.");
    public string FailedSentence => T("Das Verbinden hat nicht geklappt. Versuch es noch einmal.", "Connecting did not work. Try again.");
    public string TimedOutSentence => T("Im Browser kam keine Antwort. Versuch es noch einmal.", "There was no answer from the browser. Try again.");
    public string RefusedSentence => T("Novel Studio kennt dieses Programm nicht mehr. Verbinde es neu.", "Novel Studio does not know this program any more. Connect it again.");

    public string AddressHeading => T("Wo läuft Novel Studio?", "Where is Novel Studio?");
    public string AddressSentence => T("Gib die Adresse ein, unter der du Novel Studio im Browser öffnest.", "Enter the address you open Novel Studio at in your browser.");
    public string AddressLabel => T("Adresse von Novel Studio", "Address of Novel Studio");
    public string AddressWrong => T("Das ist keine passende Adresse. Beispiel: https://studio.example.com", "That is not a usable address. Example: https://studio.example.com");
    public string AddressButton => T("Weiter", "Continue");

    public string BrowserHeading => T("Warte auf den Browser", "Waiting for your browser");
    public string BrowserSentence => T("Klick im Browser auf „Erlauben“. Danach geht es hier von selbst weiter.", "Click “Allow” in your browser. It goes on here by itself.");
    public string CancelButton => T("Abbrechen", "Cancel");

    public string SetupHeading => T("Wird eingerichtet", "Setting up");
    public string SetupSentence => T("Nur beim ersten Mal. Du kannst das Fenster schließen.", "Only the first time. You can close the window.");
    public string SetupPausedSentence => T("Was schon geladen ist, bleibt erhalten.", "What is already loaded is kept.");
    public string PartLibraries => T("Programmteile laden", "Load the program parts");
    public string PartInstall => T("Programmteile einbauen", "Install the program parts");
    public string PartModels => T("Stimmen laden", "Load the voices");
    public string Overall => T("insgesamt", "overall");
    public string Tempo => T("Tempo", "speed");
    public string TimeLeft => T("noch etwa", "about");
    public string Done => T("fertig", "done");
    public string Of(long done, long total) => T($"{Gigabytes(done)} von {Gigabytes(total)} GB", $"{Gigabytes(done)} of {Gigabytes(total)} GB");
    public string Pieces(long done, long total) => T($"{done} von {total}", $"{done} of {total}");
    public string PieceCount(long total) => T($"{total} Teile", $"{total} parts");
    public string Gb(long bytes) => $"{Gigabytes(bytes)} GB";
    public string Speed(long? bytes) => bytes is { } b ? Math.Round(b / 1e6).ToString("0", CultureInfo.InvariantCulture) + " MB/s" : "–";
    public string Minutes(int? seconds) => seconds is { } s ? T($"{Math.Max(1, (s + 59) / 60)} Min.", $"{Math.Max(1, (s + 59) / 60)} min") : "–";
    public string Details => T("Details", "Details");
    public string Less => T("Weniger", "Less");
    public string Now(SetupProgress p) => p.Now.Length == 0 ? "" : p.Installing
        ? T($"Gerade: {p.Now} wird eingebaut", $"Now: installing {p.Now}")
        : T($"Gerade: {p.Now}", $"Now: {p.Now}");
    public string BackgroundButton => T("Im Hintergrund weiter", "Go on in the background");
    public string ContinueButton => T("Weiter", "Go on");
    public string ProgressName(int percent) => T($"Fortschritt {percent} %", $"Progress {percent} %");

    public string ReadyHeading => T("Alles bereit", "All set");
    public string ReadySentence => T("Füge in Novel Studio ein Kapitel ein. Gesprochen wird dann hier auf dem PC.", "Add a chapter in Novel Studio. It is then spoken here on this PC.");
    public string OpenButton => T("Novel Studio öffnen", "Open Novel Studio");
    public string SpeakingHeading => T("Spricht gerade", "Speaking");
    public string SpeakingSentence => T("Dein PC arbeitet an einem Kapitel.", "Your PC is working on a chapter.");
    public string WaitingHeading => T("Wartet auf freien Speicher", "Waiting for free memory");
    public string WaitingSentence => T("Andere Programme brauchen gerade den Arbeitsspeicher. Es geht von selbst weiter.", "Other programs need the memory right now. It goes on by itself.");
    public string PausedHeading => T("Pausiert", "Paused");
    public string PausedSentence => T("Dein PC spricht gerade nichts. Kapitel warten, bis du fortsetzt.", "Your PC speaks nothing for now. Chapters wait until you resume.");
    public string PauseButton => T("Pause", "Pause");
    public string ResumeButton => T("Weiter", "Resume");
    public string OfflineHeading => T("Novel Studio nicht erreichbar", "Cannot reach Novel Studio");
    public string OfflineSentence => T("Sobald die App wieder antwortet, geht es von selbst weiter.", "It goes on by itself as soon as the app answers again.");
    public string StartingHeading => T("Einen Moment", "One moment");
    public string StartingSentence => T("Das Sprechprogramm startet.", "The speaking program is starting.");

    public string GameHeading => T("Macht gerade Pause", "Taking a break");
    public string GameSentence => T("Ein Spiel oder Film läuft im Vollbild. Danach geht es von selbst weiter.", "A game or film fills the screen. It goes on by itself afterwards.");
    public string GameButton => T("Trotzdem weitermachen", "Go on anyway");

    public string FolderHeading => T("Wohin mit den Stimmen?", "Where should the voices go?");
    public string FolderSentence => T("Sie brauchen etwa 15 GB. Du kannst sie später verschieben.", "They need about 15 GB. You can move them later.");
    public string FolderTitle => T("Ordner", "Folder");
    public string ChooseFolderButton => T("Ordner wählen", "Choose folder");
    public string SetUpButton => T("Einrichten", "Set up");
    public string FolderPickerTitle => T("Ordner für die Stimmen", "Folder for the voices");
    public string FolderRoom(string drive, long free) => T(
        $"Auf {drive} sind {free >> 30} GB frei. Danach bleiben etwa {Math.Max(0, free - FolderRules.FinalBytes) >> 30} GB.",
        $"{free >> 30} GB are free on {drive}. About {Math.Max(0, free - FolderRules.FinalBytes) >> 30} GB are left afterwards.");
    public string Refusal(FolderRefusal why, string drive) => why switch
    {
        FolderRefusal.TooSmall => T($"Auf {drive} ist zu wenig Platz. Es braucht etwa 25 GB.", $"Not enough room on {drive}. About 25 GB are needed."),
        FolderRefusal.NotFixed => T("Das geht nur auf einer festen Festplatte in diesem PC, nicht auf einem Netzlaufwerk oder USB-Stick.", "It only works on a drive built into this PC, not on a network drive or a USB stick."),
        FolderRefusal.SystemFolder => T("In Ordnern von Windows oder von Programmen geht das nicht. Wähl einen anderen.", "That does not work in folders of Windows or of programs. Choose another one."),
        FolderRefusal.TooLong => T("Der Weg zu diesem Ordner ist zu lang. Wähl einen kürzeren.", "The path to this folder is too long. Choose a shorter one."),
        FolderRefusal.OtherFiles => T("Dieser Ordner kann nicht benutzt werden: Darin liegt schon etwas anderes.", "This folder cannot be used: something else is in it."),
        _ => "",
    };
    public string DriveGoneHeading => T("Ordner nicht erreichbar", "Folder not reachable");
    public string DriveGoneSentence(string letter) => T($"Die Stimmen liegen auf {letter}, und das ist gerade nicht da. Schließ das Laufwerk an und versuch es noch einmal.", $"The voices are on {letter}, which is not there right now. Connect the drive and try again.");

    public string TagSpeaking => T("Spricht gerade", "Speaking");
    public string TagReady => T("Bereit", "Ready");
    public string TagPaused => T("Pausiert", "Paused");
    public string TagWaiting => T("Wartet", "Waiting");
    public string TagOffline => T("Keine Verbindung", "Offline");
    public string TagProblem => T("Problem", "Problem");
    public string MinutesLeft(int minutes) => T($"noch etwa {minutes} Min.", $"about {minutes} min left");
    public string ChapterName(string chapter) => int.TryParse(chapter, out _) ? T($"Kapitel {chapter}", $"Chapter {chapter}") : chapter;
    public string Sentences(int done, int total) => T($"Satz {done} von {total}", $"Sentence {done} of {total}");
    public string SentenceCount(int total) => T($"{total} Sätze", $"{total} sentences");
    public string Next => T("Danach", "Next");
    public string OtherChapter => T("Ein anderes Kapitel", "Another chapter");
    public string Title(string chapter, bool own) => own ? ChapterName(chapter) : OtherChapter;
    public string TagTranslating => T("Übersetzt gerade", "Translating");
    public string Lines(int done, int total) => T($"Zeile {done} von {total}", $"Line {done} of {total}");
    public string LineCount(int total) => T($"{total} Zeilen", $"{total} lines");
    public string LinesOpen(int count) => T($"{count} Zeilen übrig", $"{count} lines left");
    public string StepTranslate => T("Übersetzen", "Translate");
    public string StepVoices => T("Stimmen", "Voices");
    public string StepSentences => T("Sätze", "Sentences");
    public string StepMix => T("Zusammensetzen", "Putting together");
    public string Narrator => T("Erzähler", "Narrator");
    public string NowSentence(string? figure, int? number) => T($"Gerade: {figure ?? Narrator}, Satz {number}", $"Now: {figure ?? Narrator}, sentence {number}");
    public string SentencesOpen(int count) => T($"{count} Sätze übrig", $"{count} sentences left");
    public string SpeakNow => T("Jetzt sprechen", "Speak now");
    public string SpeakNowName(string chapter) => $"{SpeakNow}: {chapter}";
    public string SpeakNext => T("Als Nächstes sprechen", "Speak next");
    public string TrayLeft(int minutes) => T($"noch {minutes} Min.", $"{minutes} min left");
    public string LoadingModel => T("Lädt das Stimmenmodell. Das dauert am Anfang ein paar Minuten.", "Loading the voice model. At the start this takes a few minutes.");
    public string LoadingShort => T("Lädt das Stimmenmodell", "Loading the voice model");
    public string MemoryShort(double free, double need) => T($"Frei sind {Tenth(free)} GB Arbeitsspeicher, gebraucht werden {Tenth(need)} GB.", $"{Tenth(free)} GB of memory are free, {Tenth(need)} GB are needed.");
    private string Tenth(double value)
    {
        var text = value.ToString("0.0", CultureInfo.InvariantCulture);
        return german ? text.Replace('.', ',') : text;
    }
    public string GamesSwitch => T("Bei Spielen pausieren", "Pause for games");
    public string GamesHint => T("Auch bei Filmen im Vollbild", "Also for full-screen films");
    public string Voices => T("Stimmen", "Voices");
    public string MoveButton => T("Verschieben", "Move");
    public string OpenAppButton => T("Novel Studio öffnen", "Open Novel Studio");
    public string MovingHeading => T("Wird verschoben", "Moving");
    public string MovingSentence => T("Die Stimmen ziehen um. Danach geht es von selbst weiter.", "The voices are moving. It goes on by itself afterwards.");
    public string MoveFailed => T("Das Verschieben hat nicht geklappt. Die Stimmen sind noch im alten Ordner.", "Moving did not work. The voices are still in the old folder.");

    public string UsedName(int percent) => T($"Auf dem Laufwerk danach belegt: {percent} %", $"Used on the drive afterwards: {percent} %");
    public string StepName(string step, string value, bool done, bool running) =>
        $"{step}: {value}, {(done ? Done : running ? T("läuft", "running") : T("noch nicht", "not yet"))}";

    public string YourSite => T("Deine Novel-Studio-Seite", "Your Novel Studio site");
    public string ChangeButton => T("Ändern", "Change");
    public string ConnectHint => T("Dein Browser öffnet sich. Dort klickst du auf „Erlauben“ und bist wieder in Novel Studio. Es bleibt keine leere Seite offen.", "Your browser opens. There you click “Allow” and are back in Novel Studio. No empty page stays open.");
    public string WindowTitle => T("Novel Studio Sprechprogramm", "Novel Studio Speaker");

    public string RetryButton => T("Erneut versuchen", "Try again");

    public (string Heading, string Sentence) Problem(string code, bool runtimeMissing = false, string drive = "C:") => code switch
    {
        ProblemException.NoCard => (T("Keine passende Grafikkarte", "No suitable graphics card"), T("Zum Sprechen braucht es eine NVIDIA-Grafikkarte mit mindestens 8 GB.", "Speaking needs an NVIDIA graphics card with at least 8 GB.")),
        ProblemException.DiskFull => (T("Zu wenig Speicherplatz", "Not enough disk space"), T($"Mach etwa 25 GB auf dem Laufwerk {drive} frei.", $"Free about 25 GB on drive {drive}.")),
        ProblemException.DownloadFailed => (T("Herunterladen abgebrochen", "Download failed"), T("Prüf deine Internetverbindung. Was schon geladen ist, bleibt erhalten.", "Check your internet connection. What is already loaded is kept.")),
        ProblemException.InstallFailed when runtimeMissing => (T("Etwas fehlt in Windows", "Something is missing in Windows"), T("Installier die „Microsoft Visual C++ Redistributable“ (x64) und versuch es noch einmal.", "Install the “Microsoft Visual C++ Redistributable” (x64) and try again.")),
        ProblemException.InstallFailed => (T("Einrichten fehlgeschlagen", "Setup failed"), T("Versuch es noch einmal. Hilft das nicht, starte den PC neu.", "Try again. If that does not help, restart the PC.")),
        _ => (T("Sprechen abgebrochen", "Speaking stopped"), T("Das Sprechen ist mehrmals abgestürzt. Versuch es noch einmal.", "Speaking crashed several times. Try again.")),
    };

    public string TrayOpen => T("Öffnen", "Open");
    public string TrayAutostart => T("Mit Windows starten", "Start with Windows");
    public string TrayDisconnect => T("Verbindung trennen", "Disconnect");
    public string TrayQuit => T("Beenden", "Quit");

    public string UninstallQuestion => T("Das Sprechprogramm und alles, was es geladen hat, wird entfernt. Fortfahren?", "The speaking program and everything it loaded will be removed. Continue?");
    public string UninstallDone => T("Das Sprechprogramm ist entfernt.", "The speaking program has been removed.");

    public string PageFailedHeading => T("Nicht verbunden", "Not connected");
    public string PageBack => T("Zurück zu Novel Studio", "Back to Novel Studio");
    public string PageFailed => T("Das Verbinden hat nicht geklappt. Starte es im Sprechprogramm noch einmal.", "Connecting did not work. Start it again in the speaking program.");
    public string PageNotHere => T("Hier gibt es nichts.", "Nothing here.");

    public static int Percent(double fraction) => (int)Math.Floor(Math.Clamp(fraction, 0, 1) * 100);

    public string Gigabytes(long bytes)
    {
        var text = (Math.Max(0, bytes) / 1e9).ToString("0.0", CultureInfo.InvariantCulture);
        return german ? text.Replace('.', ',') : text;
    }
}
