namespace RomTrace.Trace.Tests;

public sealed class KnockCollectorTests
{
    private static readonly KnockSettings Settings = new()
    {
        FallingValues = ["Test Knock Correction"],
        RisingValues = [],
        DetailValues = [],
    };

    private static List<LiveValue> Row(double? load, double correction)
    {
        return
        [
            new LiveValue("P1", "Test Load", "g/rev", load?.ToString() ?? "", load),
            new LiveValue("P2", "Test Knock Correction", "degrees", correction.ToString(), correction),
        ];
    }

    [Fact]
    public void Add_KeepsEachKnock_WithItsRowAndWhen()
    {
        var collector = new KnockCollector();

        Assert.False(collector.Add(Row(1.0, 0), "10:00:00", Settings));
        Assert.True(collector.Add(Row(2.0, -1.4), "10:00:01", Settings));

        KnockEvent knock = Assert.Single(collector.Events);
        Assert.Equal("10:00:01", knock.When);
        Assert.Equal(2.0, knock.Values[0].Number);
    }

    [Fact]
    public void AValueMissedInTheKnocksRow_HasItsLastNumber()
    {
        var collector = new KnockCollector();
        collector.Add(Row(1.5, 0), "10:00:00", Settings);

        collector.Add(Row(null, -1.4), "10:00:01", Settings); // the load wasn't read this time

        KnockEvent knock = Assert.Single(collector.Events);
        Assert.Equal(1.5, knock.Values[0].Number);
        Assert.Equal("1.5", knock.Values[0].Text);
    }

    [Fact]
    public void AValueUnticked_ForgetsItsLastNumber()
    {
        var collector = new KnockCollector();
        collector.Add(Row(1.5, 0), "10:00:00", Settings);
        collector.Add([new LiveValue("P2", "Test Knock Correction", "degrees", "0", 0)], "10:00:01", Settings); // load unticked

        collector.Add(Row(null, -1.4), "10:00:02", Settings); // ticked again, but missed this time

        KnockEvent knock = Assert.Single(collector.Events);
        Assert.Null(knock.Values[0].Number);
    }

    [Fact]
    public void StartNewLog_KeepsTheKnocks_ButDoesntCompareWithTheRowBefore()
    {
        var collector = new KnockCollector();
        collector.Add(Row(1.0, 0), "a", Settings);
        collector.Add(Row(1.0, -1.4), "b", Settings);

        collector.StartNewLog();
        collector.Add(Row(1.0, -2.8), "c", Settings); // the first row of the next log

        Assert.Equal(["b"], collector.Events.Select(knock => knock.When));
    }

    [Fact]
    public void Clear_ForgetsTheKnocks()
    {
        var collector = new KnockCollector();
        collector.Add(Row(1.0, 0), "a", Settings);
        collector.Add(Row(1.0, -1.4), "b", Settings);

        collector.Clear();

        Assert.Empty(collector.Events);
        Assert.False(collector.Add(Row(1.0, -2.8), "c", Settings)); // nothing to compare with
    }

    [Fact]
    public void AMissedReading_IsFilledFromItsOwnColumn_WhenAnotherIsIdentical()
    {
        var collector = new KnockCollector();
        collector.Add(RowWithTwoLoads(1.5, 2.5, 0), "a", Settings);

        collector.Add(RowWithTwoLoads(null, 2.6, -1.4), "b", Settings); // the first load wasn't read
        collector.Add(RowWithTwoLoads(1.7, null, -2.8), "c", Settings); // nor the second, this time

        Assert.Equal([1.5, 2.6], LoadsOf(collector.Events[0]));
        Assert.Equal([1.7, 2.6], LoadsOf(collector.Events[1]));
    }

    [Fact]
    public void AMissedReading_IsntFilledFromAnIdenticalValueThatWasUnticked()
    {
        var collector = new KnockCollector();
        collector.Add(RowWithTwoLoads(1.5, 2.5, 0), "a", Settings);

        collector.Add(Row(null, -1.4), "b", Settings); // the first load is unticked, and the second wasn't read

        KnockEvent knock = Assert.Single(collector.Events);
        Assert.Null(knock.Values[0].Number);
    }

    private static List<LiveValue> RowWithTwoLoads(double? firstLoad, double? secondLoad, double correction)
    {
        // The second load has the same ID, name and units as the first.
        return [Row(firstLoad, correction)[0], .. Row(secondLoad, correction)];
    }

    private static List<double?> LoadsOf(KnockEvent knock)
    {
        return [knock.Values[0].Number, knock.Values[1].Number];
    }
}
