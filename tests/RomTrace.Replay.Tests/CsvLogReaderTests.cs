using RomTrace.Core;
using RomTrace.Trace;

namespace RomTrace.Replay.Tests;

public sealed class CsvLogReaderTests
{
    // Made-up parameters, as logger.json would name them.
    private static readonly List<LoggableValue> Known =
    [
        new("P8", "Engine Speed", "rpm"),
        new("P2", "Engine Load", "g/rev"),
        // Two values of one name, told apart by their units, except in psi.
        new("P20", "Made Up Boost", "bar"),
        new("P20", "Made Up Boost", "psi"),
        new("E21", "Made Up Boost", "kPa"),
        new("E21", "Made Up Boost", "psi"),
    ];

    private static LoggedRun Read(string text)
    {
        return CsvLogReader.Read("test.csv", new StringReader(text), Known);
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

    // Reads a log with one column of this heading, and returns its only value.
    private static LiveValue ReadColumn(string heading)
    {
        LoggedRun run = Read($"Time,Elapsed (ms),{heading}\n2026-10-29 10:15:00.000,0,1\n");
        return Assert.Single(Assert.Single(run.Rows));
    }

    [Theory]
    [InlineData("Made Up Boost (bar)", "P20")]
    [InlineData("Made Up Boost (kPa)", "E21")]
    [InlineData("made up boost (KPA)", "E21")] // capitals don't matter
    [InlineData("Engine Speed (1/min)", "P8")] // an old log, with the units written another way
    public void Read_FindsTheParameter_ByNameAndUnits(string heading, string id)
    {
        LiveValue value = ReadColumn(heading);

        Assert.Equal(id, value.Id);
        Assert.Empty(value.OtherIds);
    }

    [Theory]
    [InlineData("Made Up Boost (psi)")]  // both are logged in psi
    [InlineData("Made Up Boost (inHg)")] // neither is, so the units don't help
    public void Read_AColumnThatCouldBeEitherOfTwoParameters_HasBothIds(string heading)
    {
        LiveValue value = ReadColumn(heading);

        Assert.Equal("P20", value.Id);
        Assert.Equal(["E21"], value.OtherIds);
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

    private static TimeSpan? LengthOf(string text)
    {
        return CsvLogReader.LengthOf(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)));
    }

    [Fact]
    public void LengthOf_IsTheTimeOfTheLastCompleteRow()
    {
        TimeSpan? length = LengthOf(
            "Time,Elapsed (ms),Engine Speed (rpm)\r\n" +
            "2026-10-29 10:15:00.000,0,2450\r\n" +
            "2026-10-29 10:15:01.500,1500,2500\r\n" +
            "2026-10-29 10:15:01.600,16"); // still being written

        Assert.Equal(TimeSpan.FromMilliseconds(1500), length);
    }

    // A stream that counts how many bytes are read from it. Every kind of read comes through
    // this one: in a class made from MemoryStream, the others are passed on to it.
    private sealed class CountingStream(byte[] bytes) : MemoryStream(bytes)
    {
        public long BytesRead { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = base.Read(buffer, offset, count);
            BytesRead += read;
            return read;
        }
    }

    [Fact]
    public void LengthOf_ALongLog_ReadsOnlyItsEnd()
    {
        var text = new System.Text.StringBuilder("Time,Elapsed (ms),Engine Speed (rpm)\n");
        for (int row = 0; row < 5000; row++)
        {
            text.Append($"2026-10-29 10:15:00.000,{row * 100},2450\n");
        }
        var stream = new CountingStream(System.Text.Encoding.UTF8.GetBytes(text.ToString()));

        Assert.Equal(TimeSpan.FromMilliseconds(499_900), CsvLogReader.LengthOf(stream));
        Assert.True(stream.BytesRead <= 8192, $"read {stream.BytesRead} bytes");
    }

    [Fact]
    public void LengthOf_ALogOfOneRow_IsThatRowsTime()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(250), LengthOf("Time,Elapsed (ms),Engine Speed (rpm)\n2026-10-29 10:15:00.250,250,2450\n"));
    }

    [Fact]
    public void LengthOf_ALogEndingInABlankLine_IsTheTimeOfTheLastRow()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(100), LengthOf("Time,Elapsed (ms),Engine Speed (rpm)\n2026-10-29 10:15:00.100,100,2450\n\r\n"));
    }

    [Fact]
    public void LengthOf_ALastRowLongerThanThePartRead_IsNull()
    {
        // Only the end of this row is read, so its time can't be found.
        string longRow = $"2026-10-29 10:15:00.100,100,{new string('9', 10_000)}\n";

        Assert.Null(LengthOf("Time,Elapsed (ms),Engine Speed (rpm)\n" + longRow));
    }

    [Fact]
    public void LengthOf_ALogWithNoRows_IsNull()
    {
        Assert.Null(LengthOf("Time,Elapsed (ms),Engine Speed (rpm)\n"));
        Assert.Null(LengthOf("Time,Elapsed (ms)")); // the header still being written
        Assert.Null(LengthOf(""));
    }
}
