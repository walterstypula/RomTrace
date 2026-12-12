namespace RomTrace.Trace.Tests;

public sealed class TableTraceTests
{
    // A made-up 3 x 2 table: load across the top, engine speed down the side.
    private static readonly TracedAxis Load = new("P1", "Load", "g/rev", [0.5, 1.0, 1.5]);
    private static readonly TracedAxis Speed = new("P2", "Speed", "RPM", [1000, 3000]);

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
        var trace = new TableTrace(2, 1, new TracedAxis("P1", "Load", "", []), null, null, "");

        Assert.Null(trace.Add([Value("P1", "g/rev", 1)]));
    }

    [Fact]
    public void ResetHits_StartsTheHeatMapAgain_AndChangeAxesKeepsIt()
    {
        var trace = new TableTrace(3, 2, Load, Speed, null, "");
        trace.Add([Value("P1", "g/rev", 0.5), Value("P2", "rpm", 1000)]);

        trace.ChangeAxes(Load, new TracedAxis("P2", "Speed", "RPM", [2000, 4000]));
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

    // Made-up axes whose definition gives only a name, no logger parameter.
    private static readonly TracedAxis NamedLoad = new(LogParam: null, "Made Up Load", "g/rev", [0.5, 1.0, 1.5]);
    private static readonly TracedAxis NamedSpeed = new(LogParam: null, "Made Up Speed", "RPM", [1000, 3000]);

    [Fact]
    public void Add_AnAxisWithNoLogParam_FollowsTheValueOfItsName()
    {
        var trace = new TableTrace(3, 2, NamedLoad, NamedSpeed, null, "");

        TracePoint? point = trace.Add([Value("P9", "rpm", 3000, "Made Up Speed"), Value("", "g/rev", 1.5, "Made Up Load")]);

        Assert.Equal(new TracePoint(2, 1, 2, 1), point);
        Assert.True(trace.Follows(Value("P9", "rpm", 3000, "Made Up Speed")));
    }

    [Fact]
    public void Add_AnAxisWithNoLogParam_IgnoresCapitalsAndSpacesAtTheEnds()
    {
        var trace = new TableTrace(3, 1, NamedLoad, y: null, null, "");

        TracePoint? point = trace.Add([Value("", "G/REV", 1.0, "  made up LOAD ")]);

        Assert.Equal(new TracePoint(1, 0, 1, 0), point);
    }

    [Fact]
    public void Add_AnAxisWithNoLogParam_InOtherUnits_PlacesNothing()
    {
        var trace = new TableTrace(3, 1, NamedLoad, y: null, null, "");

        Assert.Null(trace.Add([Value("", "g/min", 1.0, "Made Up Load")]));
        Assert.False(trace.Follows(Value("", "g/min", 1.0, "Made Up Load")));
    }

    [Fact]
    public void Add_AnAxisWithNoLogParam_AndNoValueOfItsName_PlacesNothing()
    {
        var trace = new TableTrace(3, 1, NamedLoad, y: null, null, "");

        Assert.Null(trace.Add([Value("", "g/rev", 1.0, "Made Up Load Two"), Value("P1", "g/rev", 1.0, "Load")]));
    }

    [Fact]
    public void Add_AnAxisWithNoName_AndNoLogParam_MatchesNothing()
    {
        var trace = new TableTrace(3, 1, new TracedAxis(null, " ", "", [0.5, 1.0, 1.5]), y: null, null, "");

        Assert.Null(trace.Add([Value("", "", 1.0, "")]));
    }

    [Fact]
    public void Add_AnAxisWithALogParam_UsesItAndNotTheName()
    {
        var load = new TracedAxis("P1", "Made Up Load", "g/rev", [0.5, 1.0, 1.5]);
        var trace = new TableTrace(3, 1, load, y: null, null, "");

        // The value of the axis's name comes first, but it's another logger parameter.
        TracePoint? point = trace.Add([Value("P7", "g/rev", 0.5, "Made Up Load"), Value("P1", "g/rev", 1.5, "Other Name")]);

        Assert.Equal(new TracePoint(2, 0, 2, 0), point);
        Assert.False(trace.Follows(Value("P7", "g/rev", 0.5, "Made Up Load")));
        Assert.Null(trace.Add([Value("P7", "g/rev", 0.5, "Made Up Load")]));
    }

    [Fact]
    public void Add_AnAxisFoundByName_UsesTheEcusValue_BeforeADevicesOfTheSameName()
    {
        var trace = new TableTrace(3, 1, NamedLoad, y: null, null, "");
        LiveValue fromDevice = Value("", "g/rev", 0.5, "Made Up Load");
        LiveValue fromEcu = Value("P1", "g/rev", 1.5, "Made Up Load");

        // The device's comes first in the row, but the ECU's is used.
        Assert.Equal(new TracePoint(2, 0, 2, 0), trace.Add([fromDevice, fromEcu]));
        Assert.Equal([fromEcu, fromDevice], trace.InTableOrder([fromDevice, fromEcu]));
    }

    [Fact]
    public void Add_AnAxisFoundByName_UsesADevicesValue_WhenTheEcuHasNone()
    {
        var trace = new TableTrace(3, 1, NamedLoad, y: null, null, "");
        LiveValue fromDevice = Value("", "g/rev", 0.5, "Made Up Load");
        LiveValue ecuInOtherUnits = Value("P1", "g/min", 1.5, "Made Up Load");

        Assert.Equal(new TracePoint(0, 0, 0, 0), trace.Add([ecuInOtherUnits, fromDevice]));
    }

    [Fact]
    public void InTableOrder_PutsAnAxisFoundByName_First()
    {
        var trace = new TableTrace(3, 1, NamedLoad, y: null, null, "");
        LiveValue coolant = Value("P4", "C", 80, "Made Up Coolant");
        LiveValue load = Value("", "g/rev", 1, "Made Up Load");

        Assert.Equal([load, coolant], trace.InTableOrder([coolant, load]));
    }
}
