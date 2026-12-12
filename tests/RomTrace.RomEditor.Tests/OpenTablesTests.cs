namespace RomTrace.RomEditor.Tests;

/// <summary>
/// The list of open tables: their order, and which is in front.
/// </summary>
public sealed class OpenTablesTests
{
    private readonly OpenTables _tables = new();

    private void Open(params string[] names)
    {
        foreach (string name in names)
        {
            _tables.Open(name);
        }
    }

    [Fact]
    public void WithNothingOpen_ThereIsNoFrontOne()
    {
        Assert.Empty(_tables.Names);
        Assert.Null(_tables.Front);
    }

    [Fact]
    public void EachOneOpened_GoesAtTheEnd_AndInFront()
    {
        Open("Fuel", "Timing", "Boost");

        Assert.Equal(["Fuel", "Timing", "Boost"], _tables.Names);
        Assert.Equal("Boost", _tables.Front);
    }

    [Fact]
    public void OpeningOneAgain_BringsItToTheFront_WhereItIs_AndNeverTwice()
    {
        Open("Fuel", "Timing", "Boost");

        _tables.Open("Fuel");

        Assert.Equal(["Fuel", "Timing", "Boost"], _tables.Names);
        Assert.Equal("Fuel", _tables.Front);
    }

    [Fact]
    public void ClosingTheFrontOne_BringsBackTheOneInFrontBeforeIt()
    {
        Open("Fuel", "Timing", "Boost");
        _tables.Open("Fuel"); // in front before it: Boost, then Timing

        _tables.Close("Fuel");
        Assert.Equal("Boost", _tables.Front);

        _tables.Close("Boost");
        Assert.Equal("Timing", _tables.Front);

        _tables.Close("Timing");
        Assert.Null(_tables.Front);
        Assert.Empty(_tables.Names);
    }

    [Fact]
    public void ClosingOneBehind_LeavesTheFrontOneInFront_AndIsNeverComeBackTo()
    {
        Open("Fuel", "Timing", "Boost");

        _tables.Close("Timing");
        Assert.Equal(["Fuel", "Boost"], _tables.Names);
        Assert.Equal("Boost", _tables.Front);

        _tables.Close("Boost");
        Assert.Equal("Fuel", _tables.Front);
    }

    [Fact]
    public void ClosingOneThatIsntOpen_DoesNothing()
    {
        Open("Fuel");

        _tables.Close("Timing");

        Assert.Equal(["Fuel"], _tables.Names);
        Assert.Equal("Fuel", _tables.Front);
    }

    [Fact]
    public void Renaming_KeepsTheTabsPlace_AndItsTurnInFront()
    {
        Open("Fuel", "Timing", "Boost");

        _tables.Rename("Timing", "Advance");

        Assert.Equal(["Fuel", "Advance", "Boost"], _tables.Names);
        Assert.Equal("Boost", _tables.Front);
        _tables.Close("Boost");
        Assert.Equal("Advance", _tables.Front);
    }

    [Fact]
    public void RenamingToOneThatIsOpen_ClosesTheOldOne()
    {
        Open("Fuel", "Timing", "Boost");

        _tables.Rename("Boost", "Fuel");

        Assert.Equal(["Fuel", "Timing"], _tables.Names);
        Assert.Equal("Timing", _tables.Front);
    }

    [Fact]
    public void RenamingToTheSameName_OrOneThatIsntOpen_ChangesNothing()
    {
        Open("Fuel", "Timing");

        _tables.Rename("Fuel", "Fuel");
        _tables.Rename("Boost", "Idle");

        Assert.Equal(["Fuel", "Timing"], _tables.Names);
        Assert.Equal("Timing", _tables.Front);
    }

    [Fact]
    public void OneMoreThanTheMost_IsRefused_AndChangesNothing_ButAnOpenOneStillComesForward()
    {
        for (int i = 1; i <= 12; i++)
        {
            _tables.Open($"Table {i}");
        }
        Assert.True(_tables.IsFull);

        var refused = Assert.Throws<InvalidOperationException>(() => _tables.Open("Table 13"));
        Assert.Equal("12 tables are open, and that's the most there can be. Close one first.", refused.Message);
        Assert.Equal(12, _tables.Names.Count);
        Assert.Equal("Table 12", _tables.Front);

        _tables.Open("Table 3");
        Assert.Equal("Table 3", _tables.Front);

        _tables.Close("Table 5");
        Assert.False(_tables.IsFull);
        _tables.Open("Table 13");
        Assert.Equal("Table 13", _tables.Names.Last());
    }

    [Fact]
    public void Clear_ClosesThemAll()
    {
        Open("Fuel", "Timing");

        _tables.Clear();

        Assert.Empty(_tables.Names);
        Assert.Null(_tables.Front);
    }

    [Fact]
    public void TheNames_AreACopy_ThatLaterChangesDontTouch()
    {
        Open("Fuel");
        List<string> before = _tables.Names;

        _tables.Open("Timing");

        Assert.Equal(["Fuel"], before);
    }
}
