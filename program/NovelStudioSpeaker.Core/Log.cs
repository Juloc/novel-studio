using System.Text.RegularExpressions;

namespace NovelStudio.Speaker;

/// <summary>A small log that turns over, and never holds a key: what looks like one, and every secret it was told about, is blanked.</summary>
public sealed partial class Log(string folder, long most = 1_000_000)
{
    private readonly object _lock = new();
    private readonly List<string> _secrets = [];

    public string File { get; } = Path.Combine(folder, "speaker.log");

    [GeneratedRegex(@"cak_[A-Za-z0-9_-]+|(?<=(code|code_verifier|state)=)[^&\s""]+|(?<=Bearer )\S+")]
    private static partial Regex Secretive();

    public void Secret(string value)
    {
        if (value.Length < 8) return;
        lock (_lock) _secrets.Add(value);
    }

    public void Write(string message)
    {
        lock (_lock)
        {
            foreach (var secret in _secrets) message = message.Replace(secret, "***", StringComparison.Ordinal);
            message = Secretive().Replace(message, "***");
            try
            {
                Directory.CreateDirectory(folder);
                if (new FileInfo(File) is { Exists: true } info && info.Length > most)
                    System.IO.File.Move(File, Path.Combine(folder, "speaker.1.log"), true);
                System.IO.File.AppendAllText(File, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
            catch (IOException) { /* a full disk or a reader that holds the file: the log is not worth stopping for */ }
            catch (UnauthorizedAccessException) { }
        }
    }
}
