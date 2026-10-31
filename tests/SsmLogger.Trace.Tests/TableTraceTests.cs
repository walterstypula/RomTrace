namespace SsmLogger.Trace.Tests;

public sealed class TableTraceTests
{
    // A made-up 3 x 2 table: load across the top, engine speed down the side.
    private static readonly TracedAxis Load = new("P1", "g/rev", [0.5, 1.0, 1.5]);
    private static readonly TracedAxis Speed = new("P2", "RPM", [1000, 3000]);

    private static LiveValue Value(string id, string units, double? number, string name = "")
    {
        return new LiveValue(id, name, units, number?.ToString() ?? "", number);
    }

    [Fact]
    public void Add_FindsWhereTheCarIs_AndCountsTheNearestCell()
    {
        var trace = new TableTrace(3, 2, Load, Speed, valueLogParam: null, valueUnits: "");

        TracePoint? point = trace.Add([Value("P2", "rpm", 2500), Value("P1", "g/rev", 1.2)]);

        Assert.NotNull(point);
        Assert.Equal(1.4, point.X, precision: 9);
        Assert.Equal(0.75, point.Y, precision: 9);
        Assert.Equal(1, point.Column);
        Assert.Equal(1, point.Row);
        Assert.Equal([0, 0, 0, 0, 1, 0], trace.Hits);
    }

    [Fact]
    public void Locate_FindsWhereTheCarIs_WithoutCountingIt()
    {
        var trace = new TableTrace(3, 2, Load, Speed, null, "");

        TracePoint? point = trace.Locate([Value("P2", "rpm", 2500), Value("P1", "g/rev", 1.2)]);

        Assert.NotNull(point);
        Assert.Equal(1, point.Column);
        Assert.Equal(1, point.Row);
        Assert.Equal([0, 0, 0, 0, 0, 0], trace.Hits);
    }

    [Fact]
    public void Add_WithoutAnAxisValue_PlacesNothing()
    {
        var trace = new TableTrace(3, 2, Load, Speed, null, "");

        Assert.Null(trace.Add([Value("P1", "g/rev", 1.2)]));             // no engine speed
        Assert.Null(trace.Add([Value("P1", "g/rev", 1.2), Value("P2", "rpm", null)])); // no value in it
        Assert.Null(trace.Add([Value("P1", "g/min", 1.2), Value("P2", "rpm", 2000)])); // other units
        Assert.Equal([0, 0, 0, 0, 0, 0], trace.Hits);
    }

    [Fact]
    public void Add_OnARow_NeedsOnlyTheAxisAcross()
    {
        var trace = new TableTrace(3, 1, Load, y: null, null, "");

        TracePoint? point = trace.Add([Value("P1", "g/rev", 1.5)]);

        Assert.Equal(new TracePoint(2, 0, 2, 0), point);
    }

    [Fact]
    public void Add_AnAxisWithFixedLabels_CantBeFollowed()
    {
        var trace = new TableTrace(2, 1, new TracedAxis("P1", "", []), null, null, "");

        Assert.Null(trace.Add([Value("P1", "g/rev", 1)]));
    }

    [Fact]
    public void ResetHits_StartsTheHeatMapAgain_AndChangeAxesKeepsIt()
    {
        var trace = new TableTrace(3, 2, Load, Speed, null, "");
        trace.Add([Value("P1", "g/rev", 0.5), Value("P2", "rpm", 1000)]);

        trace.ChangeAxes(Load, new TracedAxis("P2", "RPM", [2000, 4000]));
        Assert.Equal([1, 0, 0, 0, 0, 0], trace.Hits);

        trace.ResetHits();
        Assert.Equal([0, 0, 0, 0, 0, 0], trace.Hits);
    }

    [Fact]
    public void InTableOrder_PutsTheAxesFirst_ThenTheTablesValue_ThenTheRest()
    {
        var trace = new TableTrace(3, 2, Load, Speed, valueLogParam: "P3", valueUnits: "degrees");
        LiveValue coolant = Value("P4", "C", 80);
        LiveValue timing = Value("P3", "degrees", 20);
        LiveValue speed = Value("P2", "rpm", 2000);
        LiveValue load = Value("P1", "g/rev", 1);

        List<LiveValue> ordered = trace.InTableOrder([coolant, timing, speed, load]);

        Assert.Equal([load, speed, timing, coolant], ordered);
    }

    [Fact]
    public void InTableOrder_KeepsTwoValuesThatReadTheSame()
    {
        var trace = new TableTrace(3, 2, Load, Speed, null, "");
        LiveValue boost = new("", "Boost", "psi", "5", 5);
        LiveValue sameAgain = new("", "Boost", "psi", "5", 5); // from a second device

        Assert.Equal(2, trace.InTableOrder([boost, sameAgain]).Count);
    }

    [Fact]
    public void Follows_TheAxesValues_AndTheTablesOwn_InTheTablesUnits()
    {
        var trace = new TableTrace(3, 2, Load, Speed, valueLogParam: "P3", valueUnits: "degrees");

        Assert.True(trace.Follows(Value("P1", "g/rev", 1)));
        Assert.True(trace.Follows(Value("P2", "rpm", 2000)));
        Assert.True(trace.Follows(Value("P3", "degrees", 20)));
        Assert.False(trace.Follows(Value("P4", "C", 80)));
        Assert.False(trace.Follows(Value("P2", "Hz", 2000))); // the right value, in other units
    }
}
