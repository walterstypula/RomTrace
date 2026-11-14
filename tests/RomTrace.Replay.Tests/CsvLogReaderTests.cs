using RomTrace.Trace;

namespace RomTrace.Replay.Tests;

public sealed class CsvLogReaderTests
{
    // Made-up parameters, as logger.json would name them.
    private static readonly Dictionary<string, string> Ids = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Engine Speed"] = "P8",
        ["Engine Load"] = "P2",
    };

    private static LoggedRun Read(string text)
    {
        return CsvLogReader.Read("test.csv", new StringReader(text), Ids);
    }

    [Fact]
    public void Read_GivesEachRowItsTime_AndEachValueItsParameter()
    {
        LoggedRun run = Read(
            "Time,Elapsed (ms),Engine Speed (rpm),Engine Load (g/rev),Wideband AFR (AFR)\n" +
            "2026-10-29 10:15:00.000,0,2450,1.20,14.7\n" +
            "2026-10-29 10:15:00.100,100,2500,,14.5\n");

        Assert.Equal([TimeSpan.Zero, TimeSpan.FromMilliseconds(100)], run.Times);
        Assert.Equal(TimeSpan.FromMilliseconds(100), run.Duration);

        IReadOnlyList<LiveValue> first = run.Rows[0];
        Assert.Equal(new LiveValue("P8", "Engine Speed", "rpm", "2450", 2450), first[0]);
        Assert.Equal(new LiveValue("P2", "Engine Load", "g/rev", "1.20", 1.2), first[1]);
        // Not in logger.json, so no ID: a device's value.
        Assert.Equal(new LiveValue("", "Wideband AFR", "AFR", "14.7", 14.7), first[2]);

        // An empty field is no value.
        Assert.Equal(new LiveValue("P2", "Engine Load", "g/rev", "", null), run.Rows[1][1]);
    }

    [Fact]
    public void Read_AHeadingInQuotes_CanHaveACommaInIt()
    {
        LoggedRun run = Read("Time,Elapsed (ms),\"Boost, Target (psi)\"\n2026-10-29 10:15:00.000,0,12\n");

        Assert.Equal("Boost, Target", run.Rows[0][0].Name);
        Assert.Equal("psi", run.Rows[0][0].Units);
    }

    [Fact]
    public void Read_SkipsALineCutShort()
    {
        LoggedRun run = Read("Time,Elapsed (ms),Engine Speed (rpm)\n2026-10-29 10:15:00.000,0,2450\n2026-10-29 10:1");

        Assert.Single(run.Rows);
    }

    [Fact]
    public void Read_SkipsALineCutShortAfterItsTime()
    {
        LoggedRun run = Read(
            "Time,Elapsed (ms),Engine Speed (rpm),Engine Load (g/rev)\n" +
            "2026-10-29 10:15:00.000,0,2450,1.20\n" +
            "2026-10-29 10:15:00.100,100,24");

        Assert.Single(run.Rows);
    }

    [Fact]
    public void Read_AValueInQuotes_CanHaveThousandsCommas()
    {
        LoggedRun run = Read("Time,Elapsed (ms),Engine Speed (rpm)\n2026-10-29 10:15:00.000,0,\"2,450\"\n");

        Assert.Equal(2450, run.Rows[0][0].Number);
    }

    [Fact]
    public void Read_SkipsALineWithTooManyFields()
    {
        // An old log wrote "2,450" without quotes, which would push every value along a column.
        LoggedRun run = Read(
            "Time,Elapsed (ms),Engine Speed (rpm),Engine Load (g/rev)\n" +
            "2026-10-29 10:15:00.000,0,2,450,1.20\n" +
            "2026-10-29 10:15:00.100,100,2500,1.25\n");

        Assert.Equal(2500, Assert.Single(run.Rows)[0].Number);
    }

    [Fact]
    public void Read_NoRowWithTheRightNumberOfFields_SaysWhy()
    {
        var error = Assert.Throws<InvalidDataException>(() => Read(
            "Time,Elapsed (ms),Engine Speed (rpm)\n" +
            "2026-10-29 10:15:00.000,0,2,450\n"));

        Assert.StartsWith("None of test.csv's rows can be read", error.Message);
    }

    [Fact]
    public void Read_SkipsALastLineCutOffInsideItsLastValue()
    {
        // The power went after "13" of "1350": every field is there, but the value isn't whole.
        LoggedRun run = Read(
            "Time,Elapsed (ms),Engine Speed (rpm)\r\n" +
            "2026-10-29 10:15:00.000,0,2450\r\n" +
            "2026-10-29 10:15:00.100,100,13");

        Assert.Equal(2450, Assert.Single(run.Rows)[0].Number);
    }

    [Fact]
    public void Read_AFileThatIsntALog_SaysSo()
    {
        var error = Assert.Throws<InvalidDataException>(() => Read("Name,Value\nA,1\n"));

        Assert.Contains("isn't a RomTrace log", error.Message);
    }
}
