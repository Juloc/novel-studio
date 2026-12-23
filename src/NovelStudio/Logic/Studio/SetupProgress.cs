namespace NovelStudio.Studio;

/// <summary>The state of one step of the setup.</summary>
public enum StepState { Ahead, Now, Done }

/// <summary>One step of the setup as the page shows it; <see cref="Done"/> and <see cref="Total"/> are null while the program did not say them (bytes, for install a number of libraries).</summary>
public readonly record struct SetupStep(string Name, StepState State, long? Done, long? Total);

/// <summary>
/// The three steps of the setup (libraries, install, models) from what a program reports (docs/PROGRAM.md). The models load while the libraries are installed, so more than one step may run. A program of an older version
/// names only one step and its amount.
/// </summary>
public static class SetupProgress
{
    public static SetupStep[] Of(long[]? parts, string? step, long? done, long? total) =>
        parts is { Length: 6 } ? FromParts(parts) : FromStep(step, done, total);

    private static SetupStep[] FromParts(long[] parts)
    {
        var steps = new SetupStep[Speakers.Parts.Length];
        for (var i = 0; i < steps.Length; i++)
        {
            var (done, total) = (parts[2 * i], parts[2 * i + 1]);
            var state = total > 0 && done >= total ? StepState.Done : done > 0 ? StepState.Now : StepState.Ahead;
            steps[i] = new(Speakers.Parts[i], state, done, total);
        }
        // the install begins when its parts are there, before it has counted the first
        if (steps[0].State == StepState.Done && steps[1].State == StepState.Ahead) steps[1] = steps[1] with { State = StepState.Now };
        // nothing moves yet, or between two steps: the first that is not done is the one at work
        if (!steps.Any(s => s.State == StepState.Now) && Array.FindIndex(steps, s => s.State != StepState.Done) is >= 0 and var first)
            steps[first] = steps[first] with { State = StepState.Now };
        return steps;
    }

    private static SetupStep[] FromStep(string? step, long? done, long? total)
    {
        // python and libraries are the loading of the program parts; an older program does not say when they are installed
        var at = step == "models" ? 2 : 0;
        return [.. Speakers.Parts.Select((name, i) => i == at
            ? new SetupStep(name, StepState.Now, total > 0 ? done : null, total > 0 ? total : null)
            : new SetupStep(name, i < at ? StepState.Done : StepState.Ahead, null, null))];
    }
}
