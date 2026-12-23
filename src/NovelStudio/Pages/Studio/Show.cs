using System.Globalization;
using Base.Ui;

namespace NovelStudio.Studio;

/// <summary>How the pages of the studio put a chapter in words: its state, its length and how far it is.</summary>
internal static class Show
{
    public static bool Running(string state) => state is not (Words.Done or Words.Failed);

    public static string StateKey(string state) => "state." + state;

    public static string Length(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Round(seconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>A rough share of the whole way, for the bar of the list.</summary>
    public static int Progress(string state, int pieces, int sounds) => state switch
    {
        Words.Splitting => 2,
        Words.Figures => 8,
        Words.Labelling => 15,
        Words.Voices => 25,
        Words.Speaking => 30 + (pieces == 0 ? 0 : 60 * sounds / pieces),
        Words.Mixing => 95,
        _ => 100,
    };

}

/// <summary>Several parts one after another, without an element of their own.</summary>
internal sealed class Group(params IComponent[] parts) : IComponent
{
    public void Write(ref Html h)
    {
        foreach (var part in parts) part.Write(ref h);
    }
}

/// <summary>A fact written by code (a time of day, a day) where only a component fits.</summary>
internal sealed class Written(Cell<object?> write) : IComponent
{
    public void Write(ref Html h) => write(ref h, null);
}
