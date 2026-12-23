using System.Text.RegularExpressions;

namespace NovelStudio.Speaker;

public sealed record LockedFile(string Name, string Url, long Size, string Sha256, string Requirement)
{
    public string FileName => Uri.UnescapeDataString(Url[(Url.LastIndexOf('/') + 1)..]);
}

/// <summary>worker/requirements.lock: above each requirement the line <c># file: bytes address</c>, which the program downloads itself.</summary>
public static partial class LockFile
{
    [GeneratedRegex(@"^# file: (?<size>[0-9]+) (?<url>\S+)\n(?<requirement>(?<name>[A-Za-z0-9._-]+)==\S+ \\\n\s+--hash=sha256:(?<sha>[0-9a-f]{64}))$", RegexOptions.Multiline | RegexOptions.ExplicitCapture)]
    private static partial Regex Entry();

    public static IReadOnlyList<LockedFile> Parse(string text)
    {
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var files = Entry().Matches(text).Select(m => new LockedFile(m.Groups["name"].Value, m.Groups["url"].Value,
            long.Parse(m.Groups["size"].Value, System.Globalization.CultureInfo.InvariantCulture), m.Groups["sha"].Value, m.Groups["requirement"].Value)).ToList();
        // every requirement must have its file, or something would be installed that nothing fetched
        var named = text.Split('\n').Count(l => l.Length > 0 && !l.StartsWith('#') && !l.StartsWith('-') && !char.IsWhiteSpace(l[0]));
        return named == files.Count && files.Count > 0 ? files : throw new InvalidDataException("requirements.lock: a requirement without its file line");
    }
}
