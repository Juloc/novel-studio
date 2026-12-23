namespace NovelStudio.Speaker.Tests;

public class ProgressTests
{
    private static Parts Of(long libraries, long installed, long models) => new(new(libraries, 3_000_000_000), new(installed, 40), new(models, 10_000_000_000));

    [Fact]
    public void Percent_covers_the_whole_and_never_goes_back()
    {
        var meter = new SetupMeter(TimeProvider.System);
        Assert.Equal(0, meter.Percent(Of(0, 0, 0)));
        var half = meter.Percent(Of(3_000_000_000, 20, 4_000_000_000));
        Assert.InRange(half, 45, 60);
        Assert.Equal(half, meter.Percent(Of(1_000_000_000, 0, 0)));       // a resend, a reinstall: it stays
        Assert.Equal(99, meter.Percent(Of(3_000_000_000, 39, 10_000_000_000)));
        Assert.Equal(100, meter.Percent(Of(3_000_000_000, 40, 10_000_000_000)));
        meter.Reset();
        Assert.Equal(0, meter.Percent(Of(0, 0, 0)));
    }

    [Fact]
    public void Speed_is_the_mean_of_the_last_seconds_and_absent_when_nothing_is_loaded()
    {
        var clock = new Clock();
        var meter = new SetupMeter(clock);
        Assert.Null(meter.Speed(0));
        clock.Add(TimeSpan.FromSeconds(1));
        Assert.Null(meter.Speed(50_000_000));       // too short to say
        clock.Add(TimeSpan.FromSeconds(1));
        Assert.InRange(meter.Speed(100_000_000)!.Value, 45_000_000, 55_000_000);
        for (var i = 0; i < 12; i++)
        {
            clock.Add(TimeSpan.FromSeconds(1));
            meter.Speed(100_000_000);
        }
        Assert.Null(meter.Speed(100_000_000));
        clock.Add(TimeSpan.FromSeconds(1));
        meter.Speed(0);       // a new run counts from zero: no negative speed
        Assert.Null(meter.Speed(0));
    }

    [Fact]
    public void Time_left_from_the_bytes_to_load_and_absent_while_not_known()
    {
        Assert.Equal(130, SetupMeter.Left(Of(0, 0, 0), 100_000_000));
        Assert.Null(SetupMeter.Left(Of(0, 0, 0), null));
        Assert.Null(SetupMeter.Left(Of(3_000_000_000, 10, 10_000_000_000), 100_000_000));       // only the install is left
    }
}
