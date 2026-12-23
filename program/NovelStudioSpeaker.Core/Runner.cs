using System.Text.Json;
using System.Text.Json.Nodes;

namespace NovelStudio.Speaker;

/// <summary>
/// Keeps the worker running as a child: reads its events and starts it again when it ends by itself (after 5, 30 and 120 seconds);
/// after three times in ten minutes it is a problem. A refused key ends it at once.
/// </summary>
public sealed class Runner(IProcesses processes, Log log, TimeProvider clock, Func<TimeSpan, CancellationToken, Task>? wait = null)
{
    private static readonly int[] Pauses = [5, 30, 120];
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    private readonly Func<TimeSpan, CancellationToken, Task> _wait = wait ?? Task.Delay;

    public async Task RunAsync(Command worker, Action<string> state, CancellationToken ct)
    {
        List<DateTimeOffset> ends = [];
        while (true)
        {
            var refused = false;
            var code = await processes.RunAsync(worker, line =>
            {
                if (State(line) is { } said)
                {
                    refused |= said == "refused";
                    state(said);
                }
                else log.Write("worker: " + line);
            }, ct);
            ct.ThrowIfCancellationRequested();
            if (refused || code == 3) throw new RefusedException();
            var now = clock.GetUtcNow();
            ends.RemoveAll(e => now - e >= Window);
            ends.Add(now);
            log.Write($"the worker ended with {code}");
            if (ends.Count > Pauses.Length) throw new ProblemException(ProblemException.WorkerStopped);
            await _wait(TimeSpan.FromSeconds(Pauses[ends.Count - 1]), ct);
        }
    }

    /// <summary>The state of an event line <c>{"state":"…"}</c>, or null when the line is none.</summary>
    public static string? State(string line)
    {
        if (!line.StartsWith("{\"state\"", StringComparison.Ordinal)) return null;
        try
        {
            var state = (JsonNode.Parse(line) as JsonObject)?["state"]?.ToString();
            return state is "ready" or "working" or "waiting" or "offline" or "refused" ? state : null;
        }
        catch (JsonException) { return null; }
    }
}
