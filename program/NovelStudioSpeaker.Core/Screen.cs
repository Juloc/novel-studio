namespace NovelStudio.Speaker;

/// <summary>What Windows says about the screen now (the program asks; a test says).</summary>
public interface IScreen
{
    bool Busy();
}

/// <summary>Whether a game, a film or a presentation has the screen: games go first (docs/PROGRAM.md).</summary>
public static class FullScreen
{
    /// <param name="notificationState">SHQueryUserNotificationState: 1 nobody is there (locked), 2 busy, 3 full screen 3D, 4 presentation.</param>
    /// <param name="coversMonitor">The window in front fills its whole monitor.</param>
    /// <param name="titled">It still has a title bar: a maximised window, not a full screen.</param>
    /// <param name="shell">It is the desktop or the shell.</param>
    public static bool Busy(int notificationState, bool coversMonitor, bool titled, bool shell) =>
        notificationState is 2 or 3 or 4 || (notificationState != 1 && coversMonitor && !titled && !shell);
}

/// <summary>Pauses at once, goes on one minute after the screen is free; "go on anyway" holds until this full screen ends.</summary>
public sealed class GameGate(TimeProvider clock)
{
    public static readonly TimeSpan After = TimeSpan.FromMinutes(1);

    private readonly object _lock = new();
    private DateTimeOffset? _freeSince;
    private bool _paused, _anyway;

    public bool Update(bool busy)
    {
        lock (_lock)
        {
            if (busy)
            {
                _freeSince = null;
                _paused = !_anyway;
            }
            else
            {
                _anyway = false;
                _freeSince ??= clock.GetUtcNow();
                if (clock.GetUtcNow() - _freeSince >= After) _paused = false;
            }
            return _paused;
        }
    }

    public void GoOnAnyway()
    {
        lock (_lock)
        {
            _anyway = true;
            _paused = false;
        }
    }
}
