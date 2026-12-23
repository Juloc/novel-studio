using System.Globalization;

namespace NovelStudio.Speaker;

/// <summary>Every word the program says, German and English, in this one place.</summary>
public sealed class Texts(bool german)
{
    public bool German => german;

    private string T(string de, string en) => german ? de : en;

    public static Texts ForSystem() => new(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de");

    public string ConnectHeading => T("Mit Novel Studio verbinden", "Connect to Novel Studio");
    public string ConnectSentence => T("Dein Browser öffnet sich. Dort klickst du einmal auf „Erlauben“.", "Your browser opens. There you click “Allow” once.");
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

    public string SetupHeading => T("Stimmen werden geladen", "Loading the voices");
    public string SetupSentence(double fraction, long left) => T(
        $"{Percent(fraction)} % · noch {Gigabytes(left)} GB. Du kannst das Fenster schließen, es geht im Hintergrund weiter.",
        $"{Percent(fraction)} % · {Gigabytes(left)} GB to go. You can close the window, it goes on in the background.");
    public string InstallSentence => T("Wird eingerichtet. Das dauert ein paar Minuten.", "Setting up. This takes a few minutes.");
    public string CheckSentence => T("Der PC wird geprüft …", "Checking the PC …");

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
    public string ResumeButton => T("Fortsetzen", "Resume");
    public string OfflineHeading => T("Novel Studio nicht erreichbar", "Cannot reach Novel Studio");
    public string OfflineSentence => T("Sobald die App wieder antwortet, geht es von selbst weiter.", "It goes on by itself as soon as the app answers again.");
    public string StartingHeading => T("Einen Moment", "One moment");
    public string StartingSentence => T("Das Sprechprogramm startet.", "The speaking program is starting.");

    public string GameHeading => T("Macht gerade Pause", "Taking a break");
    public string GameSentence => T("Ein Spiel oder Film läuft im Vollbild. Danach geht es von selbst weiter.", "A game or film fills the screen. It goes on by itself afterwards.");
    public string GameButton => T("Trotzdem weitermachen", "Go on anyway");

    public string DriveHeading => T("Wohin mit den Stimmen?", "Where should the voices go?");
    public string DriveSentence => T("Sie brauchen etwa 15 GB.", "They need about 15 GB.");
    public string DriveName => T("Laufwerk", "Drive");
    public string DriveButton => T("Weiter", "Continue");
    public string DriveLabel(string letter, long free) => T($"{letter} · {free >> 30} GB frei", $"{letter} · {free >> 30} GB free");
    public string DriveGoneHeading => T("Laufwerk fehlt", "Drive missing");
    public string DriveGoneSentence(string letter) => T($"Das Laufwerk {letter} ist nicht da. Schließ es an und versuch es noch einmal.", $"Drive {letter} is not there. Connect it and try again.");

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

    public string PageConnected => T("Verbunden. Du kannst dieses Fenster schließen.", "Connected. You can close this window.");
    public string PageDenied => T("Nicht verbunden. Du kannst dieses Fenster schließen.", "Not connected. You can close this window.");
    public string PageFailed => T("Das Verbinden hat nicht geklappt. Starte es im Sprechprogramm noch einmal.", "Connecting did not work. Start it again in the speaking program.");
    public string PageNotHere => T("Hier gibt es nichts.", "Nothing here.");

    public static int Percent(double fraction) => (int)Math.Floor(Math.Clamp(fraction, 0, 1) * 100);

    public string Gigabytes(long bytes)
    {
        var text = (Math.Max(0, bytes) / 1e9).ToString("0.0", CultureInfo.InvariantCulture);
        return german ? text.Replace('.', ',') : text;
    }
}
