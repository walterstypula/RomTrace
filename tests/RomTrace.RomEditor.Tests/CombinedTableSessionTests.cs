using RomTrace.Trace;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Combined tables on the ROM tab: "Sample Total" is Sample Timing with Sample Advance added.
/// </summary>
/// <remarks>
/// Sample Timing is 0, 5, 10 and 15, 20, 25. Sample Advance adds 1, 1.5, 2 and 3, 3.5, 4 to
/// those cells, so the totals are 1, 6.5, 12 and 18, 23.5, 29.
/// </remarks>
public sealed class CombinedTableSessionTests : IDisposable
{
    private readonly TestRom _testRom = new();
    private readonly string _stacksFile;
    private readonly RomSession _session;
    private readonly List<RomMessage> _sent = [];

    public CombinedTableSessionTests()
    {
        _testRom.Write("test.bin");
        _stacksFile = Path.Combine(_testRom.Folder, TableStacks.FileName);
        File.WriteAllText(_stacksFile, """
            { "stacks": [ { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Sample Advance"] } ] }
            """);
        _session = new RomSession(() => _testRom.DefinitionFolder, tableStacksFile: _stacksFile);
        _session.Send += _sent.Add;
    }

    public void Dispose() => _testRom.Dispose();

    private RomStateMessage LastState => _sent.OfType<RomStateMessage>().Last();

    private RomTableMessage LastTable => _sent.OfType<RomTableMessage>().Last();

    private RomErrorMessage? LastError => _sent.OfType<RomErrorMessage>().LastOrDefault();

    private async Task OpenTotalAsync()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
    }

    [Fact]
    public async Task TheList_HasTheCombinedTable()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));

        Assert.Contains(new RomTableInfo("Sample Total", "Combined", "3D", Modified: false), LastState.Tables);
    }

    [Fact]
    public async Task Showing_It_GivesTheTotals_OnTheBaseTablesAxes()
    {
        await OpenTotalAsync();

        RomTableMessage table = LastTable;
        Assert.Equal("Sample Total", table.Name);
        Assert.Equal("Combined", table.Category);
        Assert.True(table.Combined);
        Assert.Equal(["1.0", "6.5", "12.0", "18.0", "23.5", "29.0"], table.Cells);
        Assert.Equal([1, 6.5, 12, 18, 23.5, 29], table.CellValues);
        Assert.Equal(1, table.Iam);
        Assert.True(table.Editable);
        Assert.Equal(["0.50", "1.00", "1.50"], table.X!.Labels);
        Assert.False(table.X.Editable); // changed in the base table itself
        Assert.False(table.Y!.Editable);
        Assert.Null(table.Compare);
    }

    [Fact]
    public async Task ChangingIt_ChangesTheBaseTable_AndCanBeUndone()
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [1], Value: "10"));

        Assert.Null(LastError);
        Assert.Equal("10.0", LastTable.Cells[1]);
        Assert.Equal([new ChangedValue("cells", 1, "6.5")], LastTable.Changed); // what the total was
        Assert.True(LastState.Tables.Single(t => t.Name == "Sample Total").Modified);
        Assert.True(LastState.Tables.Single(t => t.Name == "Sample Timing").Modified);

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        Assert.Equal("8.5", LastTable.Cells[1]);

        await _session.RunAsync(new RomCommand("rom.undo"));
        Assert.Equal("5.0", LastTable.Cells[1]);
    }

    [Fact]
    public async Task Pasting_GoesToTheBaseTableToo()
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.paste", Table: "Sample Total", Part: "cells", Indexes: [4], Rows: [["30", "31"]]));

        Assert.Equal(["1.0", "6.5", "12.0", "18.0", "30.0", "31.0"], LastTable.Cells);
    }

    [Fact]
    public async Task AddingAndStepping_MoveTheTotalByThatMuch()
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.add", Table: "Sample Total", Part: "cells", Indexes: [0], Amount: 2));
        Assert.Equal("3.0", LastTable.Cells[0]);

        // Sample Timing's small step is 0.2, less than the 0.5 a stored number moves it by, so
        // a step moves it one stored number.
        await _session.RunAsync(new RomCommand("rom.step", Table: "Sample Total", Part: "cells", Indexes: [0], Amount: 1));
        Assert.Equal("3.5", LastTable.Cells[0]);

        await _session.RunAsync(new RomCommand("rom.step", Table: "Sample Total", Part: "cells", Indexes: [0], Amount: -1));
        Assert.Equal("3.0", LastTable.Cells[0]);
    }

    [Fact]
    public async Task ChangingTheAdvanceTable_MarksTheCombinedTableModified_AndChangesItsTotals()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));

        await _session.RunAsync(new RomCommand("rom.add", Table: "Sample Advance", Part: "cells", Indexes: [0], Amount: 1));

        Assert.True(LastState.Tables.Single(t => t.Name == "Sample Total").Modified);
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        Assert.Equal("2.0", LastTable.Cells[0]);
    }

    [Fact]
    public async Task LiveValues_ShowWhereTheCarIsOnIt()
    {
        await OpenTotalAsync();

        _session.ShowLiveValues(
        [
            new LiveValue("P2", "Engine Speed", "rpm", "2000", 2000),
            new LiveValue("P1", "Engine Load", "g/rev", "1.5", 1.5),
        ]);

        RomTraceMessage trace = _sent.OfType<RomTraceMessage>().Last();
        Assert.Equal("Sample Total", trace.Table);
        Assert.Equal([0, 0, 0, 0, 0, 1], trace.Hits);
    }

    [Fact]
    public async Task ItsAxes_AreChangedInTheBaseTable_NotHere()
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "x", Indexes: [0], Value: "0.6"));

        Assert.Equal("These axes are Sample Timing's. Change them there.", LastError?.Text);
    }

    [Fact]
    public async Task SetIam_WorksTheTotalsOutAgain()
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.setIam", Amount: 0.5));

        Assert.Equal(0.5, LastTable.Iam);
        Assert.Equal(["0.5", "5.8", "11.0", "16.5", "21.8", "27.0"], LastTable.Cells);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.5)]
    [InlineData(double.NaN)]
    public async Task SetIam_OutsideZeroToOne_IsRefused(double iam)
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.setIam", Amount: iam));

        Assert.Equal("Couldn't change the IAM", LastError?.Title);
        Assert.Equal(1, LastTable.Iam);
    }

    [Fact]
    public async Task SetIam_OutsideZeroToOne_WhenTheKindIsntKnown_SaysItsAShare()
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.setIam", Amount: 8));

        Assert.Equal("The IAM goes from 0 to 1, as a share of the advance: 1 is all of it.", LastError?.Text);
        Assert.Equal(1, LastTable.IamTop);
    }

    [Fact]
    public async Task OnA16BitEcu_TheIam_GoesFrom0To16_AndStartsAt16()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        await OpenTotalAsync();
        Assert.Equal(16, LastTable.Iam);
        Assert.Equal(16, LastTable.IamTop);

        await _session.RunAsync(new RomCommand("rom.setIam", Amount: 8));

        Assert.Null(LastError);
        Assert.Equal(8, LastTable.Iam);
        Assert.Equal(["0.5", "5.8", "11.0", "16.5", "21.8", "27.0"], LastTable.Cells); // half the advance
    }

    [Fact]
    public async Task TheIam_KeepsItsShare_BetweenA16BitAndA32BitRom()
    {
        // test.bin is a 16-bit ROM's, and other.bin, with another ID, a 32-bit one's.
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        _testRom.WriteDefinitions("other.json", romMemModel: "SH7058", id: "TEST0002");
        _testRom.Write("other.bin", TestRom.BytesWithId("TEST0002"));
        await OpenTotalAsync();
        await _session.RunAsync(new RomCommand("rom.setIam", Amount: 8));

        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "other.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));

        Assert.Equal("32-bit", LastState.Rom!.EcuKind);
        Assert.Equal(0.5, LastTable.Iam); // 8 of 16 is half the advance, not 8 times it
        Assert.Equal(["0.5", "5.8", "11.0", "16.5", "21.8", "27.0"], LastTable.Cells);

        await _session.RunAsync(new RomCommand("rom.setIam", Amount: 0.25));
        await OpenTotalAsync();

        Assert.Equal("16-bit", LastState.Rom!.EcuKind);
        Assert.Equal(4, LastTable.Iam);
    }

    [Theory]
    [InlineData("68HC16Y5", 0)]
    [InlineData("68HC16Y5", 16)]
    [InlineData("68HC16Y5", 0.0001)]
    [InlineData("68HC16Y5", 15.9999)]
    [InlineData("SH7058", 0)]
    [InlineData("SH7058", 1)]
    [InlineData(null, 0)]
    [InlineData(null, 1)]
    public async Task SetIam_AtTheEndsOfTheRange_IsTaken(string? memModel, double iam)
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: memModel);
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.setIam", Amount: iam));

        Assert.Null(LastError);
        Assert.Equal(iam, LastTable.Iam);
    }

    [Theory]
    [InlineData("68HC16Y5", 16.0001, "The IAM goes from 0 to 16 on this ECU.")]
    [InlineData("68HC16Y5", -0.0001, "The IAM goes from 0 to 16 on this ECU.")]
    [InlineData("68HC16Y5", double.MaxValue, "The IAM goes from 0 to 16 on this ECU.")]
    [InlineData("68HC16Y5", 16.5, "The IAM goes from 0 to 16 on this ECU.")]
    [InlineData("68HC16Y5", double.NaN, "The IAM goes from 0 to 16 on this ECU.")]
    [InlineData("68HC16Y5", double.PositiveInfinity, "The IAM goes from 0 to 16 on this ECU.")]
    [InlineData("SH7058", 1.0001, "The IAM goes from 0 to 1 on this ECU.")]
    [InlineData("SH7058", 16, "The IAM goes from 0 to 1 on this ECU.")]
    [InlineData("SH7058", 8, "The IAM goes from 0 to 1 on this ECU.")]
    [InlineData("SH7058", -1, "The IAM goes from 0 to 1 on this ECU.")]
    [InlineData("SH7058", double.NegativeInfinity, "The IAM goes from 0 to 1 on this ECU.")]
    [InlineData(null, 1.0001, "The IAM goes from 0 to 1, as a share of the advance: 1 is all of it.")]
    [InlineData(null, double.NaN, "The IAM goes from 0 to 1, as a share of the advance: 1 is all of it.")]
    public async Task SetIam_OutsideTheRange_IsRefused_AndChangesNothing(string? memModel, double iam, string expected)
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: memModel);
        await OpenTotalAsync();
        RomTableMessage before = LastTable;

        await _session.RunAsync(new RomCommand("rom.setIam", Amount: iam));

        Assert.Equal("Couldn't change the IAM", LastError?.Title);
        Assert.Equal(expected, LastError?.Text);
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        Assert.Equal(before.Iam, LastTable.Iam);
        Assert.Equal(before.Cells, LastTable.Cells);
    }

    [Fact]
    public async Task OnA16BitEcu_AnIamOf0_ShowsTheBaseTableAlone()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.setIam", Amount: 0));

        Assert.Equal(0, LastTable.Iam);
        Assert.Equal(["0.0", "5.0", "10.0", "15.0", "20.0", "25.0"], LastTable.Cells);
    }

    [Fact]
    public async Task OnA16BitEcu_SetIam_SaysTheIamAsTyped()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.setIam", Amount: 8));

        Assert.Equal("Combined tables are worked out with an IAM of 8.", LastState.Status);
    }

    [Fact]
    public async Task OnA16BitEcu_TypingIntoTheCombinedTable_UsesTheShare_NotTheNumberTyped()
    {
        // At an IAM of 8 of 16, half of the first cell's advance of 1 is added, so a total of
        // 10 needs a base of 9.5. Taking 8 as the multiplier would give 2 instead.
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        await OpenTotalAsync();
        await _session.RunAsync(new RomCommand("rom.setIam", Amount: 8));

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [0], Value: "10"));

        Assert.Null(LastError);
        Assert.Equal("10.0", LastTable.Cells[0]);
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        Assert.Equal("9.5", LastTable.Cells[0]);
    }

    [Fact]
    public async Task SetIam_WithNoRomOpen_TakesAShare_ThatTheNextRomUses()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");

        await _session.RunAsync(new RomCommand("rom.setIam", Amount: 8));
        Assert.Equal("The IAM goes from 0 to 1, as a share of the advance: 1 is all of it.", LastError?.Text);

        _sent.Clear();
        await _session.RunAsync(new RomCommand("rom.setIam", Amount: 0.5));
        Assert.Null(LastError);

        await OpenTotalAsync();
        Assert.Equal(8, LastTable.Iam);
        Assert.Equal(16, LastTable.IamTop);
        Assert.Equal(["0.5", "5.8", "11.0", "16.5", "21.8", "27.0"], LastTable.Cells);
    }

    [Fact]
    public async Task AnIamThatIsntARoundNumber_ComesBackTheSame_AfterARomOfTheOtherKind()
    {
        // 4.8 of 16 is 0.3. Going from one scale to the other and back mustn't add rounding
        // that would show as 4.800000000000001 in the box.
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        _testRom.WriteDefinitions("other.json", romMemModel: "SH7058", id: "TEST0002");
        _testRom.Write("other.bin", TestRom.BytesWithId("TEST0002"));
        await OpenTotalAsync();
        await _session.RunAsync(new RomCommand("rom.setIam", Amount: 4.8));

        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "other.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        Assert.Equal(0.3, LastTable.Iam);
        Assert.Equal(1, LastTable.IamTop);

        await OpenTotalAsync();
        Assert.Equal(4.8, LastTable.Iam);
    }

    [Fact]
    public async Task AnIamTypedOnA32BitRom_IsKept_WhenOneThatCantBeToldIsOpened()
    {
        _testRom.WriteDefinitions("other.json", romMemModel: "SH7058", id: "TEST0002");
        _testRom.Write("other.bin", TestRom.BytesWithId("TEST0002"));
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "other.bin")));
        await _session.RunAsync(new RomCommand("rom.setIam", Amount: 0.25));

        await OpenTotalAsync(); // test.bin, whose definition has no memModel

        Assert.Null(LastState.Rom!.EcuKind);
        Assert.Equal(0.25, LastTable.Iam);
        Assert.Equal(1, LastTable.IamTop);
    }

    [Fact]
    public async Task CopyingIt_FromAnotherRom_IsRefused()
    {
        await OpenTotalAsync();
        _testRom.Write("other.bin");
        await _session.RunAsync(new RomCommand("rom.openCompare", File: Path.Combine(_testRom.Folder, "other.bin")));

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Total"));

        Assert.Equal("\"Sample Total\" is worked out from other tables, so that can't be done to it.", LastError?.Text);
    }

    [Fact]
    public async Task ARecipeFileThatIsntRight_StillOpensTheRom_AndSaysSo()
    {
        File.WriteAllText(_stacksFile, "{ not json");

        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));

        Assert.Null(LastError);
        Assert.Equal("test.bin", LastState.Rom!.File);
        Assert.Contains("Your own combined tables couldn't be read:", LastState.Status);
        Assert.DoesNotContain(LastState.Tables, t => t.Category == "Combined");
    }
}
