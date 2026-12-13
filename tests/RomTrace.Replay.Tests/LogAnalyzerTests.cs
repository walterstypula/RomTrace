using RomTrace.Trace;

namespace RomTrace.Replay.Tests;

/// <summary>
/// Finding the moments worth looking at in made-up logs, with a row every 100 ms.
/// </summary>
public sealed class LogAnalyzerTests
{
    private static readonly string[] Names = ["Engine Speed", "Throttle Opening Angle", "Manifold Relative Pressure", "Feedback Knock Correction"];
    private static readonly string[] Units = ["rpm", "%", "psi", "degrees"];

    // One row: engine speed, throttle, boost and knock correction. Null is a missed reading.
    private sealed record Row(double? Rpm, double? Throttle = 100, double? Boost = 10, double? Knock = 0);

    private static LoggedRun RunOf(IEnumerable<Row> rows, string[]? names = null, string[]? units = null)
    {
        names ??= Names;
        units ??= Units;
        var times = new List<TimeSpan>();
        var values = new List<IReadOnlyList<LiveValue>>();
        foreach (Row row in rows)
        {
            double?[] numbers = [row.Rpm, row.Throttle, row.Boost, row.Knock];
            var cells = new List<LiveValue>();
            for (int i = 0; i < names.Length; i++)
            {
                cells.Add(new LiveValue("", names[i], units[i], "", numbers[i]));
            }
            times.Add(TimeSpan.FromMilliseconds(values.Count * 100));
            values.Add(cells);
        }
        return new LoggedRun("test.csv", times, values);
    }

    // Engine speed climbing steadily over this many rows, flat out.
    private static List<Row> Climb(int rows, double from = 3000, double to = 6000)
    {
        var climb = new List<Row>();
        for (int i = 0; i < rows; i++)
        {
            climb.Add(new Row(from + (to - from) * i / (rows - 1)));
        }
        return climb;
    }

    // Driving gently for this many rows.
    private static List<Row> Cruise(int rows)
    {
        return Enumerable.Repeat(new Row(2500, Throttle: 15, Boost: -8), rows).ToList();
    }

    private static List<LogEvent> EventsOf(LoggedRun run, string kind)
    {
        return LogAnalyzer.Analyze(run, new KnockSettings()).Events.Where(found => found.Kind == kind).ToList();
    }

    [Fact]
    public void Analyze_GivesEachColumnsRoleAndValues()
    {
        LogAnalysisMessage analysis = LogAnalyzer.Analyze(RunOf(Cruise(2)), new KnockSettings());

        Assert.Equal(["rpm", "throttle", "boost", "knock"], analysis.Columns.Select(column => column.Role));
        Assert.Equal([0d, 100d], analysis.TimesMs);
        Assert.Equal([2500d, 2500d], analysis.Columns[0].Values);
        Assert.Equal("rpm", analysis.Columns[0].Units);
    }

    [Fact]
    public void Roles_PreferTheBestMatch_AndLeaveOutLookalikes()
    {
        string[] roles = LogColumnRoles.Assign(
            ["A/F Correction #1", "A/F Sensor #1", "Target Boost", "Boost", "Manifold Relative Pressure", "Knock Timing", "Ignition Total Timing", "Battery Voltage"],
            new KnockSettings());

        Assert.Equal(["", "af", "", "", "boost", "", "timing", ""], roles);
    }

    [Fact]
    public void Roles_UseTheKnockSettings()
    {
        var settings = new KnockSettings { FallingValues = ["My Correction"] };

        Assert.Equal(["knock", ""], LogColumnRoles.Assign(["My Correction", "Feedback Knock Correction"], settings));
    }

    [Fact]
    public void APull_IsFound_WithItsRangeAndDetail()
    {
        List<Row> rows = [.. Cruise(10), .. Climb(40), .. Cruise(10)];

        LogEvent pull = Assert.Single(EventsOf(RunOf(rows), "pull"));

        Assert.Equal("Pull 1", pull.Title);
        Assert.Equal(1000, pull.StartMs);
        Assert.Equal(4900, pull.EndMs);
        Assert.Equal("3,000 to 6,000 rpm, 10.0 psi", pull.Detail);
    }

    [Fact]
    public void AGearChange_EndsOnePull_AndStartsTheNext()
    {
        List<Row> rows = [.. Climb(30, 3000, 6000), .. Climb(30, 4000, 6500)];

        List<LogEvent> pulls = EventsOf(RunOf(rows), "pull");

        Assert.Equal(["Pull 1", "Pull 2"], pulls.Select(pull => pull.Title));
        Assert.Equal(2900, pulls[0].EndMs);
        Assert.Equal(3000, pulls[1].StartMs);
    }

    [Fact]
    public void ASmallWobble_DoesntEndAPull()
    {
        List<Row> rows = Climb(40);
        rows[20] = new Row(rows[19].Rpm - 100);

        Assert.Single(EventsOf(RunOf(rows), "pull"));
    }

    [Fact]
    public void AMissedReading_DoesntEndAPull()
    {
        List<Row> rows = Climb(40);
        rows[20] = new Row(null);
        rows[21] = new Row(rows[21].Rpm, Throttle: null);

        Assert.Single(EventsOf(RunOf(rows), "pull"));
    }

    [Fact]
    public void TooShortAClimb_IsntAPull()
    {
        Assert.Empty(EventsOf(RunOf(Climb(15)), "pull"));
    }

    [Fact]
    public void TooSmallAClimb_IsntAPull()
    {
        Assert.Empty(EventsOf(RunOf(Climb(40, 3000, 3800)), "pull"));
    }

    [Fact]
    public void AClimbWithoutFullThrottle_IsntAPull()
    {
        List<Row> rows = Climb(40).Select(row => row with { Throttle = 50 }).ToList();

        Assert.Empty(EventsOf(RunOf(rows), "pull"));
    }

    [Fact]
    public void WithNoThrottleLogged_AClimbIsAPull()
    {
        string[] names = ["Engine Speed", "Battery Voltage", "Manifold Relative Pressure", "Feedback Knock Correction"];

        Assert.Single(EventsOf(RunOf(Climb(40), names), "pull"));
    }

    [Fact]
    public void RunningFlatBeforeAClimb_IsntPartOfThePull()
    {
        string[] names = ["Engine Speed", "Battery Voltage", "Manifold Relative Pressure", "Feedback Knock Correction"];
        List<Row> flat = Enumerable.Range(0, 100).Select(i => new Row(i % 2 == 0 ? 2980 : 3000)).ToList();
        List<Row> rows = [.. flat, .. Climb(40)];

        LogEvent pull = Assert.Single(EventsOf(RunOf(rows, names), "pull"));

        Assert.Equal(10000, pull.StartMs);
    }

    [Fact]
    public void HoldingAtTheLimiter_IsntPartOfThePull()
    {
        List<Row> rows = [.. Climb(40), .. Enumerable.Repeat(new Row(6000), 20)];

        Assert.Equal(3900, Assert.Single(EventsOf(RunOf(rows), "pull")).EndMs);
    }

    [Fact]
    public void ASlowClimb_IsntAPull()
    {
        // A thousand rpm, over a minute.
        string[] names = ["Engine Speed", "Battery Voltage", "Manifold Relative Pressure", "Feedback Knock Correction"];

        Assert.Empty(EventsOf(RunOf(Climb(600, 2500, 3500), names), "pull"));
    }

    [Fact]
    public void Roles_SkipColumnsThatOnlySoundRight()
    {
        string[] roles = LogColumnRoles.Assign(
            ["Target Idle RPM", "Engine Speed", "Throttle Sensor Voltage", "Throttle Motor Duty", "Throttle Opening Angle", "A/F Sensor #1 Current", "A/F Sensor #1"],
            new KnockSettings());

        Assert.Equal(["", "rpm", "", "", "throttle", "", "af"], roles);
    }

    [Fact]
    public void WithNoEngineSpeedLogged_ThereAreNoPulls()
    {
        string[] names = ["Battery Voltage", "Throttle Opening Angle", "Manifold Relative Pressure", "Feedback Knock Correction"];

        Assert.Empty(EventsOf(RunOf(Climb(40), names), "pull"));
    }

    [Fact]
    public void AKnock_IsFound_WithTheWorstCorrection()
    {
        List<Row> rows = Cruise(20);
        rows[10] = rows[10] with { Rpm = 4100, Boost = 16.4, Knock = -1.4 };
        rows[11] = rows[11] with { Knock = -2.8 };
        rows[12] = rows[12] with { Knock = -2.8 };

        LogEvent knock = Assert.Single(EventsOf(RunOf(rows), "knock"));

        Assert.Equal(1000, knock.StartMs);
        Assert.Equal(1100, knock.EndMs);
        Assert.Equal("-2.80 degrees at 4,100 rpm, 16.4 psi", knock.Detail);
    }

    [Fact]
    public void AKnockWithMissedReadings_LeavesThemOutOfTheDetail()
    {
        List<Row> rows = Cruise(20);
        rows[10] = rows[10] with { Rpm = null, Boost = null, Knock = -1.4 };

        Assert.Equal("-1.40 degrees", Assert.Single(EventsOf(RunOf(rows), "knock")).Detail);
    }

    [Fact]
    public void AKnockAfterAMissedReading_StillShowsTheCorrection()
    {
        List<Row> rows = Cruise(20);
        rows[9] = rows[9] with { Knock = null };
        rows[10] = rows[10] with { Knock = -1.4 };

        Assert.Equal("-1.40 degrees at 2,500 rpm, -8.0 psi", Assert.Single(EventsOf(RunOf(rows), "knock")).Detail);
    }

    [Fact]
    public void AKnockHeardFromACount_DoesntShowACorrectionThatDidntMove()
    {
        string[] names = ["Engine Speed", "Knock Count", "Manifold Relative Pressure", "Feedback Knock Correction"];
        var settings = new KnockSettings { RisingValues = ["Knock Count"] };
        List<Row> rows = Cruise(20).Select(row => row with { Throttle = 0 }).ToList();
        rows[10] = rows[10] with { Throttle = 1 };

        LogEvent knock = Assert.Single(LogAnalyzer.Analyze(RunOf(rows, names), settings).Events);

        Assert.Equal("at 2,500 rpm, -8.0 psi", knock.Detail);
    }

    [Fact]
    public void KnocksFarApart_AreSeparateEvents()
    {
        List<Row> rows = Cruise(80);
        rows[10] = rows[10] with { Knock = -1.4 };
        rows[50] = rows[50] with { Knock = -1.4 };

        Assert.Equal(2, EventsOf(RunOf(rows), "knock").Count);
    }

    [Fact]
    public void ACountGoingUp_IsAKnockToo()
    {
        var settings = new KnockSettings { FallingValues = [], RisingValues = ["Feedback Knock Correction"] };
        List<Row> rows = Cruise(20);
        rows[10] = rows[10] with { Knock = 1 };

        Assert.Contains(LogAnalyzer.Analyze(RunOf(rows), settings).Events, found => found.Kind == "knock" && found.StartMs == 1000);
    }

    // A pull at a boost of 16, with one row at the given boost a second in.
    private static List<Row> PullPeakingAt(double peak)
    {
        List<Row> rows = Climb(40).Select(row => row with { Boost = 16 }).ToList();
        rows[10] = rows[10] with { Boost = peak };
        return rows;
    }

    [Fact]
    public void ABoostSpike_IsFound()
    {
        LogEvent spike = Assert.Single(EventsOf(RunOf(PullPeakingAt(19)), "boost"));

        Assert.Equal(1000, spike.StartMs);
        Assert.Equal("19.0 psi at 3,769 rpm, settling at 16.0", spike.Detail);
    }

    [Fact]
    public void ASmallOvershoot_IsntASpike()
    {
        Assert.Empty(EventsOf(RunOf(PullPeakingAt(17)), "boost"));
    }

    [Fact]
    public void BoostFallingSlowlyAsTheRevsRise_IsntASpike()
    {
        // Four psi lost over the pull is a tenth of one each row, so far less in the moments after the peak.
        List<Row> rows = Climb(40).Select((row, i) => row with { Boost = 18 - 0.1 * i }).ToList();

        Assert.Empty(EventsOf(RunOf(rows), "boost"));
    }

    [Theory]
    [InlineData("kPa", 130, 100, true)]
    [InlineData("kPa", 105, 100, false)]
    [InlineData("bar", 1.3, 1.0, true)]
    [InlineData("hPa", 1300, 1000, true)]
    [InlineData("psi gauge", 19, 16, true)]
    public void SpikeSizes_FollowTheUnits(string units, double peak, double settled, bool isSpike)
    {
        List<Row> rows = Climb(40).Select(row => row with { Boost = settled }).ToList();
        rows[10] = rows[10] with { Boost = peak };
        string[] withUnits = ["rpm", "%", units, "degrees"];

        Assert.Equal(isSpike, EventsOf(RunOf(rows, units: withUnits), "boost").Count == 1);
    }

    [Fact]
    public void BoostInUnitsItDoesntKnow_HasNoSpikes()
    {
        Assert.Empty(EventsOf(RunOf(PullPeakingAt(19), units: ["rpm", "%", "inHg", "degrees"]), "boost"));
    }

    [Fact]
    public void Events_AreInOrder()
    {
        List<Row> rows = [.. Climb(40), .. Cruise(30)];
        rows[60] = rows[60] with { Knock = -1.4 };
        rows[10] = rows[10] with { Boost = 19 };

        double[] starts = LogAnalyzer.Analyze(RunOf(rows), new KnockSettings()).Events.Select(found => found.StartMs).ToArray();

        Assert.Equal(starts.OrderBy(start => start), starts);
        Assert.Equal(3, starts.Length);
    }

    [Fact]
    public void AnEmptyLog_HasNothingInIt()
    {
        LogAnalysisMessage analysis = LogAnalyzer.Analyze(new LoggedRun("empty.csv", [], []), new KnockSettings());

        Assert.Empty(analysis.Columns);
        Assert.Empty(analysis.Events);
    }

    [Fact]
    public void TwoIdenticalKnockColumns_ThatDontChange_AreNoKnock()
    {
        string[] names = ["Engine Speed", "Throttle Opening Angle", "Feedback Knock Correction", "Feedback Knock Correction"];
        string[] units = ["rpm", "%", "degrees", "degrees"];
        // The third number is the first knock column, and the fourth is the second.
        List<Row> rows = Enumerable.Repeat(new Row(2500, Throttle: 15, Boost: 0, Knock: -3), 10).ToList();

        Assert.Empty(EventsOf(RunOf(rows, names, units), "knock"));
    }
}
