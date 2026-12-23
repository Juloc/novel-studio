namespace NovelStudio.Speaker;

public sealed record Report(string Phase, string? Step = null, long? Done = null, long? Total = null, string? Code = null, SetupProgress? Setup = null);

/// <summary>
/// What the program itself tells the app (the setup and problems; ready, working and waiting come from the worker): at a change,
/// during the setup at most every 5 seconds, else once a minute.
/// </summary>
public sealed class Reporter(TimeProvider clock)
{
    private Report? _now, _sent;
    private DateTimeOffset _at;

    public void Set(Report? report) => Volatile.Write(ref _now, report);

    /// <summary>The report to send now, or null. What is handed out counts as sent.</summary>
    public Report? Due()
    {
        var now = Volatile.Read(ref _now);
        if (now is null)
        {
            _sent = null;
            return null;
        }
        var since = clock.GetUtcNow() - _at;
        var changed = _sent is null || (_sent.Phase, _sent.Step, _sent.Code) != (now.Phase, now.Step, now.Code);
        if (!changed && !(now.Phase == "setup" && now != _sent && since >= TimeSpan.FromSeconds(5)) && since < TimeSpan.FromMinutes(1)) return null;
        _sent = now;
        _at = clock.GetUtcNow();
        return now;
    }
}
