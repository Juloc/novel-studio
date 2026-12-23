using System.Globalization;
using Base.Ui;

namespace NovelStudio.Studio;

/// <summary>How the pages of the studio put a chapter in words: its state and its length.</summary>
internal static class Show
{
    public static bool Running(string state) => state is not (Words.Done or Words.Failed);

    public static string StateKey(string state) => "state." + state;

    public static string Length(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Round(seconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }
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
