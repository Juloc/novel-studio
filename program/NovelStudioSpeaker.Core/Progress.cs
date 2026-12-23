namespace NovelStudio.Speaker;

public sealed record Amount(long Done, long Total);

/// <summary>The three parts of the setup: libraries and models in bytes, install in the number of libraries (docs/PROGRAM.md).</summary>
public sealed record Parts(Amount Libraries, Amount Install, Amount Models);

/// <summary>
/// Where the setup is. <see cref="Step"/>, <see cref="Done"/> and <see cref="Total"/> are the fields an older app knows; the rest is the
/// progress of the whole: <see cref="Percent"/> (never backwards), <see cref="Speed"/> in bytes per second (absent when nothing is
/// loaded) and <see cref="Left"/> in seconds (absent while not known). <see cref="Now"/> is the file or package in hand.
/// </summary>
public sealed record SetupProgress(string Step, long Done, long Total, Parts Parts, int Percent = 0, long? Speed = null, int? Left = null, string Now = "", bool Installing = false);

/// <summary>Percent, speed and time left. Kept for as long as the program runs, so a pause does not make the percent go back.</summary>
public sealed class SetupMeter(TimeProvider clock)
{
    // the install counts like so many bytes loaded: it takes about as long
    private const long InstallWeight = 1_500_000_000;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(8), Least = TimeSpan.FromSeconds(1.5);
    private readonly Queue<(DateTimeOffset At, long Loaded)> _samples = new();
    private int _percent;

    public void Reset()
    {
        lock (_samples)
        {
            _percent = 0;
            _samples.Clear();
        }
    }

    public int Percent(Parts parts)
    {
        var install = parts.Install.Total > 0 ? (double)parts.Install.Done / parts.Install.Total : 1;
        var all = (double)parts.Libraries.Total + parts.Models.Total + InstallWeight;
        var done = Math.Min(parts.Libraries.Done, parts.Libraries.Total) + Math.Min(parts.Models.Done, parts.Models.Total) + InstallWeight * install;
        var whole = parts.Libraries.Done >= parts.Libraries.Total && parts.Models.Done >= parts.Models.Total && parts.Install.Done >= parts.Install.Total;
        var percent = whole ? 100 : (int)Math.Clamp(Math.Floor(100 * done / all), 0, 99);
        lock (_samples) return _percent = Math.Max(_percent, percent);
    }

    /// <summary><paramref name="loaded"/> counts the bytes from the network. The speed is the mean of the last seconds.</summary>
    public long? Speed(long loaded)
    {
        lock (_samples)
        {
            var now = clock.GetUtcNow();
            if (_samples.Count > 0 && loaded < _samples.Last().Loaded) _samples.Clear();       // a new run counts from the start
            _samples.Enqueue((now, loaded));
            while (_samples.Count > 2 && now - _samples.ElementAt(1).At >= Window) _samples.Dequeue();
            var (at, then) = _samples.Peek();
            var span = now - at;
            return span >= Least && loaded > then ? (long)((loaded - then) / span.TotalSeconds) : null;
        }
    }

    /// <summary>The time the rest of the loading takes; while only the install is left it is not known.</summary>
    public static int? Left(Parts parts, long? speed)
    {
        var bytes = Math.Max(0, parts.Libraries.Total - parts.Libraries.Done) + Math.Max(0, parts.Models.Total - parts.Models.Done);
        return speed is > 0 && bytes > 0 ? (int)Math.Min(int.MaxValue, Math.Ceiling((double)bytes / speed.Value)) : null;
    }
}
