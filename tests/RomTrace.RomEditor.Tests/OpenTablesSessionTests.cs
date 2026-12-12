using RomTrace.Trace;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Several tables open at once on the ROM tab: opening, closing and bringing them forward, and
/// what happens to the ones behind. Each test has a ROM and a recipe file of its own, in a
/// temporary folder.
/// </summary>
/// <remarks>
/// The recipe file has Total 1 to Total 12, each Sample Timing with Sample Advance added, so
/// there are enough tables to fill every tab.
/// </remarks>
public sealed class OpenTablesSessionTests : IDisposable
{
    private readonly TestRom _testRom = new();
    private readonly string _recipesPath;
    private readonly RomSession _session;
    private readonly List<RomMessage> _sent = [];

    public OpenTablesSessionTests()
    {
        _testRom.Write("test.bin");
        _recipesPath = Path.Combine(_testRom.Folder, Recipes.FileName);
        WriteRecipes(AllTotals().Select(name => RecipeJson(name)));
        _session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, recipesPath: _recipesPath);
        _session.Send += _sent.Add;
    }

    public void Dispose() => _testRom.Dispose();

    private static List<string> AllTotals() => Enumerable.Range(1, OpenTables.Most).Select(number => $"Total {number}").ToList();

    private static string RecipeJson(string name, string part = "Sample Advance") =>
        $$"""{ "name": "{{name}}", "base": ["Sample Timing"], "parts": [ { "tables": ["{{part}}"], "way": "add" } ] }""";

    private void WriteRecipes(IEnumerable<string> recipes) =>
        File.WriteAllText(_recipesPath, $$"""{ "formatVersion": 2, "stacks": [ {{string.Join(", ", recipes)}} ] }""");

    private RomStateMessage LastState => _sent.OfType<RomStateMessage>().Last();

    private RomTableMessage LastTable => _sent.OfType<RomTableMessage>().Last();

    private RomTraceMessage LastTrace => _sent.OfType<RomTraceMessage>().Last();

    private RomErrorMessage? LastError => _sent.OfType<RomErrorMessage>().LastOrDefault();

    private Task OpenRomAsync() => _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));

    private async Task OpenTablesAsync(params IEnumerable<string> names)
    {
        foreach (string name in names)
        {
            await _session.RunAsync(new RomCommand("rom.openTable", Table: name, RomNumber: LastState.RomNumber));
        }
    }

    private Task CloseTableAsync(string name) =>
        _session.RunAsync(new RomCommand("rom.closeTable", Table: name, RomNumber: LastState.RomNumber));

    private Task SaveAsync(string name, string? oldName = null) =>
        _session.RunAsync(new RomCommand("rom.saveCombined", Recipe: new RecipeInfo(name, ["Sample Timing"], [new RecipePartInfo(["Sample Advance"], "add", null)]), OldName: oldName));

    private Task RemoveAsync(string name) => _session.RunAsync(new RomCommand("rom.removeCombined", Table: name));

    // Sets the first cell of a table, as the page does for the table it shows.
    private Task SetFirstCellAsync(string table, string value, int? romNumber = null) =>
        _session.RunAsync(new RomCommand("rom.set", Table: table, Part: "cells", Indexes: [0], Value: value, RomNumber: romNumber ?? LastState.RomNumber));

    // Where made-up live values put the car: 0.5 g/rev and 1000 rpm are Sample Timing's first cell.
    private static List<LiveValue> FirstCellRow() =>
    [
        new LiveValue("P1", "Engine Load", "g/rev", "0.5", 0.5),
        new LiveValue("P2", "Engine Speed", "rpm", "1000", 1000),
    ];

    private void AssertOpen(string? front, params string[] names)
    {
        Assert.Equal(names, LastState.OpenTables);
        Assert.Equal(front, LastState.OpenTable);
    }

    // ---- Opening and closing ----

    [Fact]
    public async Task OpeningTables_GivesEachATab_AndShowsTheLast()
    {
        await OpenRomAsync();
        AssertOpen(front: null);

        await OpenTablesAsync("Sample Timing", "Sample Row");

        AssertOpen("Sample Row", "Sample Timing", "Sample Row");
        Assert.Equal("Sample Row", LastTable.Name);
    }

    [Fact]
    public async Task OpeningATableThatsOpen_BringsItsTabForward()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing", "Sample Row", "Sample Timing");

        AssertOpen("Sample Timing", "Sample Timing", "Sample Row");
        Assert.Equal("Sample Timing", LastTable.Name);
    }

    [Fact]
    public async Task ACombinedTable_AskedForInOtherCapitals_HasOnlyOneTab()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Total 1", "Sample Row", "TOTAL 1");

        AssertOpen("Total 1", "Total 1", "Sample Row");
    }

    [Fact]
    public async Task ClosingTheFrontTable_ShowsTheOneInFrontBefore()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing", "Sample Row", "Sample Scalar", "Sample Timing");

        await CloseTableAsync("Sample Timing");

        AssertOpen("Sample Scalar", "Sample Row", "Sample Scalar");
        Assert.Equal("Sample Scalar", LastTable.Name);
    }

    [Fact]
    public async Task ClosingATableBehind_LeavesTheFrontOne_AndOneThatIsntOpen_DoesNothing()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing", "Sample Row");

        await CloseTableAsync("Sample Timing");
        await CloseTableAsync("Sample Timing");

        AssertOpen("Sample Row", "Sample Row");
        Assert.Null(LastError);
    }

    [Fact]
    public async Task ClosingTheLastTable_LeavesNone()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing");

        await CloseTableAsync("Sample Timing");

        AssertOpen(front: null);
        var newPage = new List<RomMessage>();
        _session.SendLastState(newPage.Add);
        Assert.IsType<RomStateMessage>(Assert.Single(newPage));
    }

    [Fact]
    public async Task A13thTable_IsRefused_AndNothingChanges()
    {
        await OpenRomAsync();
        await OpenTablesAsync(AllTotals());

        await OpenTablesAsync("Sample Timing");

        Assert.Equal("12 tables are open, and that's the most there can be. Close one first.", LastError?.Text);
        AssertOpen("Total 12", AllTotals().ToArray());
    }

    [Fact]
    public async Task With12Open_OneOfThemStillComesForward_AndAnUnknownOneGetsItsOwnError()
    {
        await OpenRomAsync();
        await OpenTablesAsync(AllTotals());

        await OpenTablesAsync("Total 3");
        Assert.Null(LastError);
        AssertOpen("Total 3", AllTotals().ToArray());

        await OpenTablesAsync("Made Up");
        Assert.Equal("This ROM has no table called \"Made Up\".", LastError?.Text);
    }

    [Fact]
    public async Task ATableThatCantBeShown_IsClosed_SayingWhy_AndTheOneBeforeItIsShown()
    {
        // A format .NET doesn't know, which only shows when the gears are written out.
        string definitions = Path.Combine(_testRom.DefinitionFolder, "sample.json");
        string good = File.ReadAllText(definitions);
        string bad = good.Replace("\"toByte\": \"x*10\", \"format\": \"0\"", "\"toByte\": \"x*10\", \"format\": \"Q\"");
        Assert.NotEqual(good, bad);
        File.WriteAllText(definitions, bad);
        await OpenRomAsync();

        await OpenTablesAsync("Sample Timing", "Sample Row");

        AssertOpen("Sample Timing", "Sample Timing");
        Assert.Equal("Sample Timing", LastTable.Name);
        Assert.StartsWith("Sample Row: ", LastError?.Text);
        Assert.Equal("Sample Row was closed, as it couldn't be shown.", LastState.Status);
        _session.ShowLiveValues(FirstCellRow());
        Assert.Equal("Sample Timing", LastTrace.Table);
    }

    [Fact]
    public async Task RenamingACombinedTable_ToAnOpenOnesName_IsRefused_AndKeepsBothTabs()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Total 1", "Total 2");

        await SaveAsync("Total 2", oldName: "Total 1");

        Assert.NotNull(LastError);
        AssertOpen("Total 2", "Total 1", "Total 2");
    }

    [Fact]
    public async Task OpeningARom_ClosesEveryTab()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing", "Sample Row");

        await OpenRomAsync();

        AssertOpen(front: null);
    }

    [Theory]
    [InlineData("rom.openTable")]
    [InlineData("rom.closeTable")]
    public async Task OpeningOrClosing_ForTheRomBefore_IsRefused(string type)
    {
        await OpenRomAsync();
        int firstRom = LastState.RomNumber;
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing");

        string table = type == "rom.openTable" ? "Sample Row" : "Sample Timing";
        await _session.RunAsync(new RomCommand(type, Table: table, RomNumber: firstRom));

        Assert.Equal("Another ROM was opened after this was sent, so it wasn't done.", LastError?.Text);
        AssertOpen("Sample Timing", "Sample Timing");
    }

    // ---- Changing tables ----

    [Fact]
    public async Task AnEditForATableBehind_ChangesThatTable_AndNotTheOneInFront()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing", "Sample Advance");
        string advanceBefore = LastTable.Cells[0];

        // The page sent it just before the other tab came forward.
        await SetFirstCellAsync("Sample Timing", "7");

        Assert.Null(LastError);
        AssertOpen("Sample Advance", "Sample Timing", "Sample Advance");
        Assert.Equal("Sample Advance", LastTable.Name);
        Assert.Equal(advanceBefore, LastTable.Cells[0]);
        await OpenTablesAsync("Sample Timing");
        Assert.Equal("7.0", LastTable.Cells[0]);
    }

    [Fact]
    public async Task AnEdit_ForTheRomBefore_ChangesNothing()
    {
        await OpenRomAsync();
        int firstRom = LastState.RomNumber;
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing");

        await SetFirstCellAsync("Sample Timing", "7", romNumber: firstRom);

        Assert.Equal("Another ROM was opened after this was sent, so it wasn't done.", LastError?.Text);
        Assert.Equal("0.0", LastTable.Cells[0]);
        Assert.False(LastState.CanUndo);
    }

    [Fact]
    public async Task AnEditForACombinedTable_RemovedSince_ChangesNothing()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing", "Total 1");
        await RemoveAsync("Total 1");

        await SetFirstCellAsync("Total 1", "7");

        Assert.Equal("This ROM has no table called \"Total 1\".", LastError?.Text);
        Assert.Equal("Sample Timing", LastTable.Name);
        Assert.Equal("0.0", LastTable.Cells[0]);
        Assert.False(LastState.CanUndo);
    }

    [Fact]
    public async Task Undo_ReachesATableBehind_AndLeavesTheFrontOneInFront()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing");
        await SetFirstCellAsync("Sample Timing", "7");
        await OpenTablesAsync("Sample Row");

        await _session.RunAsync(new RomCommand("rom.undo", RomNumber: LastState.RomNumber));

        AssertOpen("Sample Row", "Sample Timing", "Sample Row");
        Assert.False(LastState.CanUndo);
        await OpenTablesAsync("Sample Timing");
        Assert.Equal("0.0", LastTable.Cells[0]);
    }

    // ---- Combined tables ----

    [Fact]
    public async Task SavingANewCombinedTable_OpensItInATabOfItsOwn()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing");

        await SaveAsync("Brand New");

        AssertOpen("Brand New", "Sample Timing", "Brand New");
    }

    [Fact]
    public async Task SavingANewCombinedTable_With12Open_SavesIt_AndSaysWhyItWasntOpened()
    {
        await OpenRomAsync();
        await OpenTablesAsync(AllTotals());

        await SaveAsync("Brand New");

        Assert.Null(LastError);
        Assert.Contains(Recipes.ReadFile(_recipesPath).Recipes, recipe => recipe.Name == "Brand New");
        AssertOpen("Total 12", AllTotals().ToArray());
        Assert.EndsWith("Brand New wasn't opened, as 12 tables are open, and that's the most there can be. Close one first.", LastState.Status);
    }

    [Fact]
    public async Task RenamingACombinedTableBehind_RenamesItsTab_AndBringsItForward_EvenWith12Open()
    {
        await OpenRomAsync();
        await OpenTablesAsync(AllTotals());

        await SaveAsync("Renamed", oldName: "Total 2");

        List<string> expected = AllTotals();
        expected[1] = "Renamed";
        AssertOpen("Renamed", expected.ToArray());
        Assert.Equal("Renamed", LastTable.Name);
        Assert.DoesNotContain("wasn't opened", LastState.Status);
    }

    [Fact]
    public async Task RemovingACombinedTableBehind_ClosesItsTab_AndLeavesTheFrontOne()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Total 1", "Sample Row");

        await RemoveAsync("Total 1");

        AssertOpen("Sample Row", "Sample Row");
        Assert.DoesNotContain("was closed", LastState.Status);
    }

    [Fact]
    public async Task CombinedTablesThatCantBeWorkedOutAnyMore_AreAllClosed_AndEachIsNamed()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Total 1", "Sample Row", "Total 2", "Total 3");
        // Changed by hand: Total 1 needs a table the ROM hasn't got, and Total 2 is gone.
        WriteRecipes([RecipeJson("Total 1", part: "Nope"), RecipeJson("Total 3"), RecipeJson("Total 4")]);

        await RemoveAsync("Total 3");

        AssertOpen("Sample Row", "Sample Row");
        Assert.Contains("Total 1 was closed, as it can't be worked out on this ROM any more. This ROM hasn't got Nope.", LastState.Status);
        Assert.Contains("Total 2 was closed: there's no combined table called that any more.", LastState.Status);
        Assert.DoesNotContain("Total 3 was closed", LastState.Status);
    }

    [Fact]
    public async Task SavingACombinedTable_ClosesAnotherThatsGoneFromTheFile_AndSaysSo()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Total 1", "Total 2");
        WriteRecipes([RecipeJson("Total 2")]); // changed by hand

        await SaveAsync("Brand New");

        AssertOpen("Brand New", "Total 2", "Brand New");
        Assert.Contains("Total 1 was closed: there's no combined table called that any more.", LastState.Status);
    }

    // ---- Following the car ----

    [Fact]
    public async Task ATableBehind_KeepsCounting_AndItsHeatMapComesAfterItsTable()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing", "Sample Row");
        _session.ShowLiveValues(FirstCellRow());
        int sentBefore = _sent.Count;

        await OpenTablesAsync("Sample Timing");

        List<string> types = _sent.Skip(sentBefore).Select(message => message.Type).Where(type => type != "romKnocks").ToList();
        Assert.Equal(["romState", "romTable", "romTrace"], types);
        Assert.Equal("Sample Timing", LastTrace.Table);
        Assert.Null(LastTrace.Position);
        Assert.Empty(LastTrace.Values);
        Assert.Equal([1, 0, 0, 0, 0, 0], LastTrace.Hits);
    }

    [Fact]
    public async Task AChangeToTheFrontTable_DoesntSendItsHeatMapAgain()
    {
        // It would empty the page's live values until the next row.
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing");
        int sentBefore = _sent.Count;

        await SetFirstCellAsync("Sample Timing", "7");

        Assert.Equal("7.0", LastTable.Cells[0]);
        Assert.Empty(_sent.Skip(sentBefore).OfType<RomTraceMessage>());
    }

    [Fact]
    public async Task APageConnectingAgain_GetsTheTabs_TheFrontTable_AndItsHeatMap()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Sample Row", "Sample Timing");
        _session.ShowLiveValues(FirstCellRow());
        var newPage = new List<RomMessage>();

        _session.SendLastState(newPage.Add);

        Assert.Equal(["romState", "romTable", "romTrace", "romKnocks"], newPage.Select(message => message.Type));
        Assert.Equal(["Sample Row", "Sample Timing"], ((RomStateMessage)newPage[0]).OpenTables);
        Assert.Equal("Sample Timing", ((RomTableMessage)newPage[1]).Name);
        Assert.Equal([1, 0, 0, 0, 0, 0], ((RomTraceMessage)newPage[2]).Hits);
    }

    [Fact]
    public async Task AnAxisChangedBehind_MovesWhereItsRowsAreCounted()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing", "Sample Row");
        // Its speeds become 100 and 1000 rpm, so a row at 1000 rpm falls in the second row of cells.
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "y", Indexes: [0], Value: "100", RomNumber: LastState.RomNumber));
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "y", Indexes: [1], Value: "1000", RomNumber: LastState.RomNumber));
        Assert.Null(LastError);

        _session.ShowLiveValues(FirstCellRow());

        await OpenTablesAsync("Sample Timing");
        Assert.Equal([0, 0, 0, 1, 0, 0], LastTrace.Hits);
    }

    [Fact]
    public async Task AResetHeatMap_EmptiesATableBehind_Too()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing", "Sample Row");
        _session.ShowLiveValues(FirstCellRow());

        await _session.RunAsync(new RomCommand("rom.resetHeatMap"));

        await OpenTablesAsync("Sample Timing");
        Assert.Equal([0, 0, 0, 0, 0, 0], LastTrace.Hits);
    }

    [Fact]
    public async Task AReplayOpenedAndClosed_WithATableBehind_CountsItWhenItComesForward_ThenEmptiesIt()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing", "Sample Row");
        var times = new List<TimeSpan> { TimeSpan.Zero, TimeSpan.FromSeconds(1) };
        var rows = new List<IReadOnlyList<LiveValue>> { FirstCellRow(), FirstCellRow() };

        _session.UseReplayedLogs([new LogRows("made-up.csv", times, rows)]);
        await OpenTablesAsync("Sample Timing");
        Assert.Equal([2, 0, 0, 0, 0, 0], LastTrace.Hits);

        await OpenTablesAsync("Sample Row");
        _session.UseReplayedLogs([]);
        await OpenTablesAsync("Sample Timing");
        Assert.Equal([0, 0, 0, 0, 0, 0], LastTrace.Hits);
    }

    [Fact]
    public async Task RenamingTheFrontCombinedTable_KeepsItsPlaceInTheTabs()
    {
        await OpenRomAsync();
        await OpenTablesAsync("Sample Timing");
        await SaveAsync("Mine");

        await SaveAsync("Mine 2", oldName: "Mine");

        AssertOpen("Mine 2", "Sample Timing", "Mine 2");
    }
}
