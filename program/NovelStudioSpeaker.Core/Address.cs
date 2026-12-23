using System.Text.RegularExpressions;

namespace NovelStudio.Speaker;

/// <summary>Where the app is: an origin such as <c>https://studio.example.com</c>. Always https; http only for this PC.</summary>
public static partial class Address
{
    public static bool IsLoopback(string host) => host.ToLowerInvariant() is "localhost" or "127.0.0.1" or "[::1]" or "::1";

    [GeneratedRegex(@"^Novel-Studio-Speaker_(?<host>[A-Za-z0-9._-]{1,200})(\+(?<port>[0-9]{1,5}))?( ?\([0-9]{1,4}\))*\.exe$", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)]
    private static partial Regex NameShape();

    /// <summary>The address in the name of the downloaded file, or null when there is none or it is not one.</summary>
    public static string? FromFileName(string? path)
    {
        var name = path is null ? "" : path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
        var m = NameShape().Match(name);
        if (!m.Success) return null;
        var host = m.Groups["host"].Value.ToLowerInvariant();
        if (host.StartsWith('.') || host.EndsWith('.') || host.StartsWith('-') || host.Contains("..", StringComparison.Ordinal)) return null;
        var port = m.Groups["port"].Value;
        return Parse((IsLoopback(host) ? "http://" : "https://") + host + (port.Length > 0 ? ":" + port : ""));
    }

    /// <summary>A typed address as the origin it names, or null: no path, query, fragment, user or password; http only for this PC.</summary>
    public static string? Parse(string? typed)
    {
        var text = typed?.Trim() ?? "";
        if (text.Length is 0 or > 300 || text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '\\' or '@' or '#' or '?' or '*' or '%')) return null;
        if (!text.Contains("://", StringComparison.Ordinal)) text = (IsLoopback(text.Split(':', '/')[0]) ? "http://" : "https://") + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var u) || u.Host.Length == 0 || u.Port == 0) return null;
        if (u.Scheme != "https" && !(u.Scheme == "http" && IsLoopback(u.Host))) return null;
        if (u.AbsolutePath != "/" || u.Host.EndsWith('.')) return null;
        var host = u.HostNameType == UriHostNameType.IPv6 ? "[" + u.IdnHost.Trim('[', ']') + "]" : u.IdnHost;
        // .NET reads "12345" or "0x7f.1" as an IPv4 address: only one that is written as it is meant
        if (u.HostNameType == UriHostNameType.IPv4 && !text.Contains("://" + host, StringComparison.OrdinalIgnoreCase)) return null;
        if (u.HostNameType == UriHostNameType.Dns && host.All(c => char.IsAsciiDigit(c) || c == '.')) return null;
        return $"{u.Scheme}://{host}{(u.IsDefaultPort ? "" : ":" + u.Port)}".ToLowerInvariant();
    }
}
