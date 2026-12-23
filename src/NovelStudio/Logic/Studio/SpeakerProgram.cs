using System.Security.Cryptography;

namespace NovelStudio.Studio;

/// <summary>What this build of the app carries: the size and SHA-256 of the program on the PC (docs/PROGRAM.md).</summary>
public sealed record ProgramData(string Path, long Size, string Sha256);

/// <summary>
/// The program on the PC that the app carries beside its own files (the image puts it there). A build without it has no file. The hash is worked out once and kept; the file does not change while the app runs.
/// </summary>
public sealed class SpeakerProgram(string path)
{
    private ProgramData? _data;

    /// <summary>Whether this build carries the program.</summary>
    public bool Carried => _data is not null || File.Exists(path);

    public async ValueTask<ProgramData?> ReadAsync(CancellationToken ct)
    {
        if (_data is { } known) return known;
        if (!File.Exists(path)) return null;
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return _data = new ProgramData(path, stream.Length, Convert.ToHexStringLower(hash));
    }

    /// <summary>
    /// The name of the download: it carries the address of the app, so the program knows where to connect to (a port after <c>+</c>). An address that cannot stand in a file name is left out; the program then asks for it.
    /// </summary>
    public static string FileName(string host, int? port, bool https)
    {
        const string name = "Novel-Studio-Speaker";
        if (host.Length is 0 or > 200 || !host.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')) return name + ".exe";
        var other = port is { } p && p != (https ? 443 : 80) ? "+" + p : "";
        return $"{name}_{host}{other}.exe";
    }
}
