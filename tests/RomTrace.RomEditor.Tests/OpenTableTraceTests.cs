using RomTrace.Trace;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Following the car across several open tables at once, with made-up tables and values.
/// </summary>
public sealed class OpenTableTraceTests
{
    private static readonly FollowNotes NoNotes = new(null, null);
    private static readonly KnockSettings Knock = new();

    private readonly List<RomMessage> _sent = [];
    private readonly OpenTableTrace _trace;

    public OpenTableTraceTests()
    {
        _trace = new OpenTableTrace(_sent.Add, () => Knock, TimeProvider.System);
    }

    private RomTraceMessage LastTrace => _sent.OfType<RomTraceMessage>().Last();

    private static TableDefinition Definition(string name, int sizeX) => new()
    {
        Name = name,
        Category = "Made Up",
        Kind = TableKind.Table3D,
        SizeX = sizeX,
        SizeY = 1,
    };

    private static readonly TableDefinition TableA = Definition("A", sizeX: 3);
    private static readonly TableDefinition TableB = Definition("B", sizeX: 2);

    // A table of one row, going by engine speed.
    private static FollowedTable Followed(TableDefinition table, double[] speeds, int romNumber = 1)
    {
        return new FollowedTable(romNumber, table.Name, table, new TracedAxis("P2", "Engine Speed", "rpm", speeds), null, NoNotes);
    }

    private static FollowedTable A(int romNumber = 1) => Followed(TableA, [1000, 2000, 3000], romNumber);

    private static FollowedTable B() => Followed(TableB, [1000, 3000]);

    private static List<LiveValue> Row(double speed) => [new LiveValue("P2", "Engine Speed", "rpm", $"{speed}", speed)];

    private static LogRows Log(params double[] speeds)
    {
        var times = new List<TimeSpan>();
        var rows = new List<IReadOnlyList<LiveValue>>();
        foreach (double speed in speeds)
        {
            times.Add(TimeSpan.FromSeconds(times.Count));
            rows.Add(Row(speed));
        }
        return new LogRows("made-up.csv", times, rows);
    }

    private IReadOnlyList<int> HeatMapInFront() => _trace.CurrentHeatMap()!.Hits;

    [Fact]
    public void ATableBehind_CountsTheRows_ButOnlyTheOneInFrontIsSent()
    {
        _trace.Follow([A(), B()], "B");

        _trace.ShowLiveRow(Row(2000));
        _trace.ShowLiveRow(Row(3000));

        Assert.Equal(["B", "B"], _sent.OfType<RomTraceMessage>().Select(message => message.Table));
        _trace.Follow([A(), B()], "A");
        Assert.Equal([0, 1, 1], HeatMapInFront());
    }

    [Fact]
    public void ATableBehind_CountsTheRows_WithNothingToTraceInFront()
    {
        // A switch is in front: it isn't among the tables.
        _trace.Follow([A()], "Some Switch");

        _trace.ShowLiveRow(Row(1000));

        Assert.Empty(_sent);
        Assert.Null(_trace.CurrentHeatMap());
        _trace.Follow([A()], "A");
        Assert.Equal([1, 0, 0], HeatMapInFront());
    }

    [Fact]
    public void ATableClosed_AndOpenedAgain_StartsAgain()
    {
        _trace.Follow([A(), B()], "B");
        _trace.ShowLiveRow(Row(1000));

        _trace.Follow([B()], "B");
        _trace.Follow([A(), B()], "A");

        Assert.Equal([0, 0, 0], HeatMapInFront());
    }

    [Fact]
    public void ChangedAxisValues_AreUsedForATableBehindToo_AndItsHeatMapIsKept()
    {
        _trace.Follow([A(), B()], "B");
        _trace.ShowLiveRow(Row(1000));

        _trace.Follow([Followed(TableA, [100, 200, 1000]), B()], "B");
        _trace.ShowLiveRow(Row(1000));

        _trace.Follow([Followed(TableA, [100, 200, 1000]), B()], "A");
        Assert.Equal([1, 0, 1], HeatMapInFront());
    }

    [Fact]
    public void ATableOfAnotherSize_UnderTheSameName_StartsAgain()
    {
        _trace.Follow([A()], "A");
        _trace.ShowLiveRow(Row(3000));

        _trace.Follow([Followed(Definition("A", sizeX: 4), [1000, 2000, 3000, 4000])], "A");
        _trace.ShowLiveRow(Row(4000));

        Assert.Equal([0, 0, 0, 1], LastTrace.Hits);
    }

    [Fact]
    public void TheSameTable_InAnotherRom_StartsAgain()
    {
        _trace.Follow([A(romNumber: 1)], "A");
        _trace.ShowLiveRow(Row(1000));

        _trace.Follow([A(romNumber: 2)], "A");

        Assert.Equal([0, 0, 0], HeatMapInFront());
        Assert.Equal(2, _trace.CurrentHeatMap()!.RomNumber);
    }

    [Fact]
    public void AReplay_IsCountedInATableBehind_OnceItComesToTheFront_AndOnlyOnce()
    {
        _trace.Follow([A(), B()], "B");
        _trace.ShowLiveRow(Row(1000)); // a live row, which isn't in the replay's heat map

        _trace.UseReplayedLogs([Log(2000, 3000, 3000)]);
        Assert.Equal("B", LastTrace.Table);
        Assert.Equal(3, LastTrace.Hits.Sum());

        _trace.Follow([A(), B()], "A");
        Assert.Equal([0, 1, 2], HeatMapInFront());
        _trace.Follow([A(), B()], "B");
        _trace.Follow([A(), B()], "A");
        Assert.Equal([0, 1, 2], HeatMapInFront());
    }

    [Fact]
    public void ClosingAReplay_EmptiesEveryHeatMap()
    {
        _trace.Follow([A(), B()], "A");
        _trace.UseReplayedLogs([Log(2000)]);
        _trace.Follow([A(), B()], "B");

        _trace.UseReplayedLogs([]);

        Assert.Equal([0, 0], HeatMapInFront());
        _trace.Follow([A(), B()], "A");
        Assert.Equal([0, 0, 0], HeatMapInFront());
    }

    [Fact]
    public void AReset_EmptiesEveryHeatMap()
    {
        _trace.Follow([A(), B()], "B");
        _trace.ShowLiveRow(Row(1000));

        _trace.ResetHeatMap();

        Assert.Equal([0, 0], HeatMapInFront());
        _trace.Follow([A(), B()], "A");
        Assert.Equal([0, 0, 0], HeatMapInFront());
    }

    [Fact]
    public void AReset_WhileReplaying_LeavesJustTheLogs_InEveryTable()
    {
        _trace.Follow([A(), B()], "A");
        _trace.UseReplayedLogs([Log(2000, 3000)]);
        _trace.Follow([A(), B()], "B");

        _trace.ResetHeatMap();

        Assert.Equal(2, HeatMapInFront().Sum());
        _trace.Follow([A(), B()], "A");
        Assert.Equal([0, 1, 1], HeatMapInFront());
    }

    [Fact]
    public void AReplayedRow_OnlyPlacesTheCar_InTheTableInFront()
    {
        _trace.Follow([A(), B()], "B");
        _trace.UseReplayedLogs([Log(3000)]);
        _sent.Clear();

        _trace.ShowReplayedRow(Row(3000));

        RomTraceMessage message = Assert.IsType<RomTraceMessage>(Assert.Single(_sent));
        Assert.Equal("B", message.Table);
        Assert.Equal(1, message.Position!.Column);
        Assert.Equal([0, 1], message.Hits);
    }

    [Fact]
    public void NewHeatMap_IsGivenOnce_EachTimeATableComesToTheFront()
    {
        _trace.Follow([A(), B()], "A");
        RomTraceMessage first = _trace.NewHeatMap()!;
        Assert.Equal("A", first.Table);
        Assert.Null(first.Position);
        Assert.Empty(first.Values);

        // Drawn again after a change: the page has the heat map already.
        _trace.Follow([A(), B()], "A");
        Assert.Null(_trace.NewHeatMap());

        _trace.Follow([A(), B()], "B");
        Assert.Equal("B", _trace.NewHeatMap()!.Table);
        _trace.Follow([A(), B()], "Some Switch");
        Assert.Null(_trace.NewHeatMap());
        _trace.Follow([A(), B()], "B");
        Assert.Equal("B", _trace.NewHeatMap()!.Table);
    }

    [Fact]
    public void NothingIsSent_WhileHoldingTheLock()
    {
        // Each message sent waits for another thread to use the trace, which it can only do
        // if the lock is free.
        var waitedInVain = false;
        OpenTableTrace? trace = null;
        trace = new OpenTableTrace(_ =>
        {
            Task other = Task.Run(() => trace!.CurrentHeatMap());
            waitedInVain |= !other.Wait(TimeSpan.FromSeconds(10));
        }, () => Knock, TimeProvider.System);

        trace.Follow([A(), B()], "A");
        trace.ShowLiveRow(Row(1000));
        trace.UseReplayedLogs([Log(1000)]);
        trace.ShowReplayedRow(Row(1000));
        trace.ResetHeatMap();
        trace.KnockSettingsChanged();

        Assert.False(waitedInVain);
    }

    [Fact]
    public async Task RowsArriving_WhileTheTabsChange_AreEachCounted_InATableOpenAllAlong()
    {
        const int rowCount = 5000;
        var trace = new OpenTableTrace(_ => { }, () => Knock, TimeProvider.System);
        trace.Follow([A()], "A");

        Task rows = Task.Run(() =>
        {
            for (int i = 0; i < rowCount; i++)
            {
                trace.ShowLiveRow(Row(2000));
            }
        });
        do
        {
            trace.Follow([A(), B()], "B");
            trace.Follow([B(), A()], "A");
            trace.Follow([A()], "A");
        }
        while (!rows.IsCompleted);
        await rows;

        Assert.Equal([0, rowCount, 0], trace.CurrentHeatMap()!.Hits);
    }
}
