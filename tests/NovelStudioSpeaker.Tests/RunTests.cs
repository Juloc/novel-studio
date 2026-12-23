using System.Diagnostics;

namespace NovelStudio.Speaker.Tests;

public class RunTests : IDisposable
{
    private readonly Temp _temp = new();

    public void Dispose() => _temp.Dispose();

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly Command Worker = new("python", [], new Dictionary<string, string>());

    private (Runner Runner, List<double> Pauses, FakeProcesses Processes) Make(Func<int, Action<string>, int> run, TimeSpan? between = null)
    {
        var pauses = new List<double>();
        var clock = new Clock();
        var count = 0;
        var processes = new FakeProcesses((_, line, _) => Task.FromResult(run(++count, line)));
        var runner = new Runner(processes, new Log(_temp.Path), clock, (pause, _) =>
        {
            pauses.Add(pause.TotalSeconds);
            clock.Now += pause + (between ?? TimeSpan.Zero);
            return Task.CompletedTask;
        });
        return (runner, pauses, processes);
    }

    [Fact]
    public async Task Started_again_after_5_30_120_seconds_then_given_up()
    {
        var (runner, pauses, processes) = Make((_, _) => 1);
        var e = await Assert.ThrowsAsync<ProblemException>(() => runner.RunAsync(Worker, _ => { }, CancellationToken.None));
        Assert.Equal(ProblemException.WorkerStopped, e.Code);
        Assert.Equal([5, 30, 120], pauses);
        Assert.Equal(4, processes.Commands.Count);
    }

    [Fact]
    public async Task Ends_that_are_far_apart_are_not_counted_together()
    {
        using var stop = new CancellationTokenSource();
        var (runner, pauses, _) = Make((n, _) =>
        {
            if (n == 8) stop.Cancel();
            return 1;
        }, TimeSpan.FromMinutes(11));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(Worker, _ => { }, stop.Token));
        Assert.All(pauses, p => Assert.Equal(5, p));
    }

    [Theory]
    [InlineData(3, "")]
    [InlineData(1, "{\"state\":\"refused\"}")]
    public async Task A_refused_key_ends_it_at_once(int code, string line)
    {
        var (runner, pauses, _) = Make((_, say) =>
        {
            say(line);
            return code;
        });
        await Assert.ThrowsAsync<RefusedException>(() => runner.RunAsync(Worker, _ => { }, CancellationToken.None));
        Assert.Empty(pauses);
    }

    [Fact]
    public async Task Events_are_read_and_other_lines_go_to_the_log()
    {
        using var stop = new CancellationTokenSource();
        var said = new List<string>();
        var (runner, _, _) = Make((_, say) =>
        {
            say("{\"state\":\"ready\"}");
            say("12:00:00 task 1 (clip)");
            say("{\"state\":\"working\",\"kind\":\"clip\"}");
            say("{\"state\":\"nonsense\"}");
            stop.Cancel();
            return 0;
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(Worker, e => said.Add(e.State), stop.Token));
        Assert.Equal(["ready", "working"], said);
        Assert.Contains("task 1 (clip)", File.ReadAllText(Path.Combine(_temp.Path, "speaker.log")));
    }

    [Fact]
    public async Task The_child_ends_with_the_job_of_the_program()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "job objects are Windows");
        using var child = Process.Start(new ProcessStartInfo("ping", "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        var job = JobObject.Create();
        job.Add(child);
        Assert.False(child.HasExited);
        job.Dispose();          // the system does the same when the program is killed
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task A_cancel_ends_the_child_which_got_the_key_in_its_environment()
    {
        using var processes = new Processes();
        var lines = new List<string>();
        using var stop = new CancellationTokenSource();
        var environment = new Dictionary<string, string> { ["NOVEL_STUDIO_KEY"] = "k-1" };
        var command = OperatingSystem.IsWindows()
            ? new Command("cmd.exe", ["/c", "echo %NOVEL_STUDIO_KEY%& ping -n 60 127.0.0.1 >nul"], environment, _temp.Path)
            : new Command("/bin/sh", ["-c", "echo $NOVEL_STUDIO_KEY; sleep 60"], environment, _temp.Path);
        var run = processes.RunAsync(command, line => { lock (lines) lines.Add(line); }, stop.Token);
        await Wait.For(() => { lock (lines) return lines.Count > 0; });
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal("k-1", lines[0].Trim());
    }

    [Fact]
    public void Reports_at_a_change_during_setup_every_five_seconds_else_once_a_minute()
    {
        var clock = new Clock();
        var reporter = new Reporter(clock);
        Assert.Null(reporter.Due());
        reporter.Set(new Report("setup", "python", 1, 10));
        Assert.NotNull(reporter.Due());
        reporter.Set(new Report("setup", "python", 2, 10));
        clock.Now += TimeSpan.FromSeconds(4);
        Assert.Null(reporter.Due());
        clock.Now += TimeSpan.FromSeconds(1);
        Assert.Equal(2, reporter.Due()!.Done);
        reporter.Set(new Report("setup", "libraries", 0, 20));
        Assert.Equal("libraries", reporter.Due()!.Step);
        reporter.Set(new Report("problem", Code: "disk_full"));
        Assert.Equal("disk_full", reporter.Due()!.Code);
        clock.Now += TimeSpan.FromSeconds(59);
        Assert.Null(reporter.Due());
        clock.Now += TimeSpan.FromSeconds(1);
        Assert.NotNull(reporter.Due());
        reporter.Set(null);
        Assert.Null(reporter.Due());
    }
}
