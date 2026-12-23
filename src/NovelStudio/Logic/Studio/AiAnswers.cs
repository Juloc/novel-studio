using System.Text.Json;

namespace NovelStudio.Studio;

/// <summary>What the AI said about one piece.</summary>
public sealed record Label(int Piece, int Figure, string Mood, bool Sure);

/// <summary>A figure the AI proposes, and other names for a known one.</summary>
public sealed record ProposedFigure(string Name, IReadOnlyList<string> Aliases, string Sex, string Age, string Role, string Voice);
public sealed record ProposedNames(int Figure, IReadOnlyList<string> Names);
public sealed record FiguresAnswer(IReadOnlyList<ProposedFigure> New, IReadOnlyList<ProposedNames> Other);

/// <summary>The check of what the AI says (PIPELINE "2. Figures" and "3. Label", 3): only closed sets get through, junk is nothing. Pure code.</summary>
public static class AiAnswers
{
    private static readonly string[] Sexes = ["male", "female", "unknown"], Ages = ["child", "teen", "adult", "old", "unknown"];

    /// <summary>The usable labels: every asked piece exactly once, a known figure, a known mood. A piece that is missing, double or wrong is not in the result (it is asked once more).</summary>
    public static Dictionary<int, Label> Labels(string answer, IReadOnlySet<int> asked, IReadOnlySet<int> figures)
    {
        var found = new Dictionary<int, Label>();
        var twice = new HashSet<int>();
        using var doc = Parse(answer, '[', ']');
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Array) return found;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() != 4) continue;
            if (!Number(e[0], out var piece) || !asked.Contains(piece)) continue;
            if (found.ContainsKey(piece) || twice.Contains(piece)) { found.Remove(piece); twice.Add(piece); continue; }
            if (!Number(e[1], out var figure) || !figures.Contains(figure)) continue;
            if (e[2].ValueKind != JsonValueKind.String || e[2].GetString()?.ToLowerInvariant() is not { } mood || !Words.Moods.Contains(mood)) continue;
            if (e[3].ValueKind is not (JsonValueKind.True or JsonValueKind.False)) continue;
            found[piece] = new Label(piece, figure, mood, e[3].GetBoolean());
        }
        return found;
    }

    /// <summary>The figures answer <c>{"new":[...],"aliases":[{"figure":1,"names":["..."]}]}</c>. A name that does not occur in <paramref name="text"/> is dropped, and with it a figure that has none.</summary>
    public static FiguresAnswer Figures(string answer, string text, IReadOnlySet<int> known)
    {
        var made = new List<ProposedFigure>();
        var other = new List<ProposedNames>();
        using var doc = Parse(answer, '{', '}');
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object) return new FiguresAnswer(made, other);
        if (doc.RootElement.TryGetProperty("new", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var e in list.EnumerateArray().Take(60))
            {
                if (e.ValueKind != JsonValueKind.Object) continue;
                var names = Occurring(Strings(e, "aliases").Prepend(Text(e, "name", 60)), text);
                if (names.Count == 0) continue;
                made.Add(new ProposedFigure(names[0], names[1..], One(Text(e, "sex", 20), Sexes), One(Text(e, "age", 20), Ages), Text(e, "role", 100), Text(e, "voice", 200)));
            }
        if (doc.RootElement.TryGetProperty("aliases", out var more) && more.ValueKind == JsonValueKind.Array)
            foreach (var e in more.EnumerateArray().Take(60))
                if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("figure", out var n) && Number(n, out var figure) && figure > 0 && known.Contains(figure)
                    && Occurring(Strings(e, "names"), text) is { Count: > 0 } names)
                    other.Add(new ProposedNames(figure, names));
        return new FiguresAnswer(made, other);
    }

    private static List<string> Occurring(IEnumerable<string> names, string text) =>
        [.. names.Where(n => n.Length >= 2 && AsWord(text, n)).Distinct(StringComparer.OrdinalIgnoreCase).Take(10)];

    // the name as a whole word: "Al" is not in "Alter"
    private static bool AsWord(string text, string name)
    {
        for (var at = text.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + name.Length;
            if ((at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end]))) return true;
        }
        return false;
    }

    private static IEnumerable<string> Strings(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => Clean(x.GetString(), 60)).ToList()
            : [];

    private static string Text(JsonElement e, string name, int max) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? Clean(v.GetString(), max) : "";

    private static string Clean(string? s, int max)
    {
        var clean = new string([.. (s ?? "").Where(c => !char.IsControl(c))]).Trim();
        return clean.Length > max ? clean[..max] : clean;
    }

    private static string One(string value, string[] set) => set.Contains(value.ToLowerInvariant()) ? value.ToLowerInvariant() : "unknown";

    private static bool Number(JsonElement e, out int value)
    {
        value = 0;
        return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value);
    }

    // models wrap their answer in words or a code fence: what is read is from the first opening bracket to the last closing one
    private static JsonDocument? Parse(string answer, char open, char close)
    {
        var from = answer.IndexOf(open);
        var to = answer.LastIndexOf(close);
        if (from < 0 || to <= from) return null;
        try { return JsonDocument.Parse(answer.AsMemory(from, to - from + 1)); }
        catch (JsonException) { return null; }
    }
}
