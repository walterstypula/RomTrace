using SsmLogger.Trace;

namespace SsmLogger.Replay.Tests;

public sealed class ReplayerTests
{
    // A made-up log: engine speed at 0, 1 and 2 seconds.
    private static LoggedRun ThreeSeconds()
    {
        var times = new List<TimeSpan>();
        var rows = new List<IReadOnlyList<LiveValue>>();
        for (int second = 0; second < 3; second++)
        {
            double speed = 1000 + second * 1000;
            times.Add(TimeSpan.FromSeconds(second));
            rows.Add([new LiveValue("P8", "Engine Speed", "rpm", $"{speed}", speed)]);
        }
        return new LoggedRun("test.csv", times, rows);
    }

    private static double? SpeedNow(Replayer replayer)
    {
        IReadOnlyList<LiveValue>? row = replayer.CurrentRow();
        Assert.NotNull(row);
        return row[0].Number;
    }

    [Fact]
    public void Advance_MovesOn_OnlyWhilePlaying_AtTheSpeed()
    {
        var replayer = new Replayer(ThreeSeconds());

        replayer.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(TimeSpan.Zero, replayer.Position);

        replayer.Play();
        replayer.SetSpeed(2);
        replayer.Advance(TimeSpan.FromSeconds(0.5));
        Assert.Equal(TimeSpan.FromSeconds(1), replayer.Position);
        Assert.Equal(2000, SpeedNow(replayer));
    }

    [Fact]
    public void Advance_StopsAtTheEnd_AndPlayStartsAgain()
    {
        var replayer = new Replayer(ThreeSeconds());
        replayer.Play();

        replayer.Advance(TimeSpan.FromSeconds(10));
        Assert.False(replayer.Playing);
        Assert.Equal(TimeSpan.FromSeconds(2), replayer.Position);
        Assert.Equal(3000, SpeedNow(replayer));

        replayer.Play();
        Assert.Equal(TimeSpan.Zero, replayer.Position);
    }

    [Fact]
    public void CurrentRow_IsTheLastOneReadByThen()
    {
        var replayer = new Replayer(ThreeSeconds());

        replayer.Seek(TimeSpan.FromSeconds(1.9));
        Assert.Equal(2000, SpeedNow(replayer));
    }

    [Fact]
    public void SeekAndSpeed_StayInRange()
    {
        var replayer = new Replayer(ThreeSeconds());

        replayer.Seek(TimeSpan.FromSeconds(-5));
        Assert.Equal(TimeSpan.Zero, replayer.Position);
        replayer.Seek(TimeSpan.FromSeconds(50));
        Assert.Equal(TimeSpan.FromSeconds(2), replayer.Position);

        replayer.SetSpeed(100);
        Assert.Equal(Replayer.FastestSpeed, replayer.Speed);
        replayer.SetSpeed(0);
        Assert.Equal(Replayer.SlowestSpeed, replayer.Speed);
    }

    [Fact]
    public void CurrentRow_OfAnEmptyLog_IsNull()
    {
        var replayer = new Replayer(new LoggedRun("empty.csv", [], []));

        Assert.Null(replayer.CurrentRow());
    }
}
