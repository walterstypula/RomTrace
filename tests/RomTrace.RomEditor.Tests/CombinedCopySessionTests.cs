using System.Buffers.Binary;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Copying a combined table from another ROM opened to compare with, on the ROM tab.
/// </summary>
/// <remarks>
/// "Sample Total" is Sample Timing + Sample Advance × IAM. Sample Timing is 0, 5, 10 and 15, 20,
/// 25, stored as 20 to 70 ((x*.5)-10); Sample Advance adds 1, 1.5, 2 and 3, 3.5, 4 at an IAM of
/// 1, so the totals are 1, 6.5, 12 and 18, 23.5, 29.
/// </remarks>
public sealed class CombinedCopySessionTests : IDisposable
{
    private readonly TestRom _testRom = new();
    private readonly string _recipesPath;
    private readonly RomSession _session;
    private readonly List<RomMessage> _sent = [];

    public CombinedCopySessionTests()
    {
        _recipesPath = Path.Combine(_testRom.Folder, Recipes.FileName);
        File.WriteAllText(_recipesPath, """
            { "stacks": [ { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Sample Advance"] } ] }
            """);
        _session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, recipesPath: _recipesPath);
        _session.Send += _sent.Add;
    }

    public void Dispose() => _testRom.Dispose();

    private RomStateMessage LastState => _sent.OfType<RomStateMessage>().Last();

    private RomTableMessage LastTable => _sent.OfType<RomTableMessage>().Last();

    private RomErrorMessage? LastError => _sent.OfType<RomErrorMessage>().LastOrDefault();

    private RomTableInfo InTheList(string name) => LastState.Tables.Single(t => t.Name == name);

    // What a copy from the combined table shown last is sent with.
    private int CombinedNumber => LastTable.CombinedNumber!.Value;

    private async Task OpenTotalAsync(byte[]? myBytes = null)
    {
        _testRom.Write("test.bin", myBytes);
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
    }

    private async Task CompareWithAsync(byte[] bytes)
    {
        _testRom.Write("other.bin", bytes);
        await _session.RunAsync(new RomCommand("rom.openCompare", File: Path.Combine(_testRom.Folder, "other.bin")));
    }

    // The cells of one of the open ROM's tables, as shown.
    private async Task<IReadOnlyList<string>> CellsOfAsync(string table)
    {
        await _session.RunAsync(new RomCommand("rom.openTable", Table: table));
        return LastTable.Cells;
    }

    // The other ROM with its advance's last cell 5 degrees, not 4: its totals are 24 and 30
    // in the last two cells, not 23.5 and 29.
    private static byte[] WithABiggerAdvance()
    {
        byte[] bytes = TestRom.Bytes();
        bytes[0x2D3] = 20;
        return bytes;
    }

    [Fact]
    public async Task CopyingTheWholeTable_ChangesOnlyTheBase_SoTheTotalsMatch_AsOneUndoStep()
    {
        await OpenTotalAsync();
        await CompareWithAsync(WithABiggerAdvance());

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Total", CombinedNumber: CombinedNumber));

        Assert.Null(LastError);
        Assert.Equal("From other.bin: Changed 2 values. Only Sample Timing was changed; the totals match at IAM 1.", LastState.Status);
        Assert.Equal("same", InTheList("Sample Total").Compare);
        Assert.Equal(["1.0", "6.5", "12.0", "18.0", "24.0", "30.0"], LastTable.Cells);
        Assert.Equal(["0.0", "5.0", "10.0", "15.0", "20.5", "26.0"], await CellsOfAsync("Sample Timing"));
        Assert.Equal(["1.00", "2.00", "3.00", "4.00"], await CellsOfAsync("Sample Advance"));

        await _session.RunAsync(new RomCommand("rom.undo"));

        Assert.Equal(["0.0", "5.0", "10.0", "15.0", "20.0", "25.0"], await CellsOfAsync("Sample Timing"));
        Assert.False(LastState.CanUndo);
    }

    [Fact]
    public async Task CopyingSomeCells_ChangesOnlyThoseInTheBase()
    {
        await OpenTotalAsync();
        await CompareWithAsync(WithABiggerAdvance());

        await _session.RunAsync(new RomCommand("rom.copyFromCompare", Table: "Sample Total", Part: "cells", Indexes: [5], CombinedNumber: CombinedNumber));

        Assert.Null(LastError);
        Assert.Equal("From other.bin: Changed 1 value. Only Sample Timing was changed; the totals match at IAM 1.", LastState.Status);
        Assert.Equal(["1.0", "6.5", "12.0", "18.0", "23.5", "30.0"], LastTable.Cells);
        Assert.Equal("differs", InTheList("Sample Total").Compare);
    }

    [Fact]
    public async Task CopyingWhatsTheSameAlready_ChangesNothing()
    {
        await OpenTotalAsync();
        await CompareWithAsync(TestRom.Bytes());

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Total", CombinedNumber: CombinedNumber));

        Assert.Null(LastError);
        Assert.Equal("From other.bin: Nothing changed: the values are already that, or as near to it as the ROM can store.", LastState.Status);
        Assert.False(LastState.CanUndo);
    }

    [Fact]
    public async Task CopyingSelectedAxisValues_IsRefused_NamingTheBase()
    {
        await OpenTotalAsync();
        await CompareWithAsync(WithABiggerAdvance());

        await _session.RunAsync(new RomCommand("rom.copyFromCompare", Table: "Sample Total", Part: "x", Indexes: [0], CombinedNumber: CombinedNumber));

        Assert.Equal("These axes are Sample Timing's. Copy them there.", LastError?.Text);
        Assert.False(LastState.CanUndo);
    }

    [Fact]
    public async Task CopyingFromARomThatCantWorkItOut_IsRefused_WithWhy()
    {
        await OpenTotalAsync();
        File.WriteAllText(Path.Combine(_testRom.DefinitionFolder, "other.json"), """
            { "formatVersion": 1, "roms": [ {
              "base": "TESTMID",
              "romId": { "xmlId": "TEST0002", "internalIdAddress": "10", "internalIdString": "TEST0002" },
              "tables": [
                { "name": "Sample Timing", "storageAddress": "100",
                  "tables": [ { "type": "X Axis", "storageAddress": "0xE0" }, { "type": "Y Axis", "storageAddress": "f0" } ] }
              ] } ] }
            """);
        await CompareWithAsync(TestRom.BytesWithId("TEST0002"));

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Total", CombinedNumber: CombinedNumber));

        Assert.Equal("other.bin can't work this out. It hasn't got Sample Advance.", LastError?.Text);
        Assert.False(LastState.CanUndo);
    }

    [Fact]
    public async Task CopyingWithoutACombinedNumber_IsRefused()
    {
        await OpenTotalAsync();
        await CompareWithAsync(WithABiggerAdvance());

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Total"));

        Assert.Equal("The command has no combinedNumber.", LastError?.Text);
    }

    [Fact]
    public async Task CopyingAfterTheTypedValuesChanged_IsRefused()
    {
        await OpenTotalAsync();
        await CompareWithAsync(WithABiggerAdvance());
        int sentWith = CombinedNumber;
        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 0.5));

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Total", CombinedNumber: sentWith));

        Assert.Equal("A combined table's recipe or typed values changed after this was sent, so nothing was copied.", LastError?.Text);
        Assert.False(LastState.CanUndo);
    }

    [Fact]
    public async Task CopyingAfterAnotherRomWasOpenedToCompareWith_IsRefused()
    {
        await OpenTotalAsync();
        await CompareWithAsync(WithABiggerAdvance());
        int compareNumber = LastState.Compare!.Number;
        await CompareWithAsync(TestRom.Bytes());

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Total", CombinedNumber: CombinedNumber, CompareNumber: compareNumber));

        Assert.Equal("Another ROM was opened to compare with after this was sent, so nothing was copied.", LastError?.Text);
    }

    [Fact]
    public async Task CopyingTheWholeTableExactly_TakesTheirAxes_AndWorksTheCellsOutOnThem()
    {
        await OpenTotalAsync();
        // Their loads are 0.5, 1.5 and 2.5, not 0.5, 1 and 1.5, with the same base cells. The
        // advance there is at 1.5 or past it, so their totals are 1, 7, 12 and 18, 24, 29.
        byte[] theirs = TestRom.Bytes();
        BinaryPrimitives.WriteSingleBigEndian(theirs.AsSpan(0xE4), 1.5f);
        BinaryPrimitives.WriteSingleBigEndian(theirs.AsSpan(0xE8), 2.5f);
        await CompareWithAsync(theirs);
        Assert.Equal(["1.0", "7.0", "12.0", "18.0", "24.0", "29.0"], LastTable.Compare!.Cells);

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Total", CombinedNumber: CombinedNumber));

        // On the new axes, this ROM's advance adds the same as theirs, so the base needs no
        // change. Worked out on the old axes, the middle column would have changed.
        Assert.Null(LastError);
        Assert.Equal("From other.bin: Changed 2 values. Only Sample Timing was changed; the totals match at IAM 1.", LastState.Status);
        Assert.Equal("same", InTheList("Sample Total").Compare);
        Assert.Equal(["0.50", "1.50", "2.50"], LastTable.X!.Labels);
        Assert.Equal(["0.0", "5.0", "10.0", "15.0", "20.0", "25.0"], await CellsOfAsync("Sample Timing"));

        await _session.RunAsync(new RomCommand("rom.undo"));

        Assert.Equal(["0.50", "1.00", "1.50"], (await OpenAndGetAsync("Sample Timing")).X!.Labels);
        Assert.False(LastState.CanUndo);
    }

    [Fact]
    public async Task CopyingTheWholeTableExactly_WhenAPartSharesTheBasesAxis_WorksTheCellsOutOnTheAxisAsItWillBe()
    {
        // Sample Advance's rpm axis made the same bytes as Sample Timing's, so copying the base's
        // axis moves the advance's too, while the advance's cells stay where they are.
        string definitions = File.ReadAllText(TestRom.SampleDefinitionsPath);
        string sharedAxis = definitions.Replace(
            "{ \"type\": \"Y Axis\", \"storageAddress\": \"2E0\" }",
            "{ \"type\": \"Y Axis\", \"storageAddress\": \"f0\" }");
        Assert.NotEqual(definitions, sharedAxis);
        File.WriteAllText(Path.Combine(_testRom.DefinitionFolder, "sample.json"), sharedAxis);
        await OpenTotalAsync();
        // Their rpm is 1500 and 2000, not 1000 and 2000, and their first base cell is 10, not 0.
        // Their advance is on the same rpm, so their totals are 11, 6.5, 12 and 18, 23.5, 29.
        byte[] theirs = TestRom.Bytes();
        BinaryPrimitives.WriteUInt16BigEndian(theirs.AsSpan(0xF0), 750);
        theirs[0x100] = 40;
        await CompareWithAsync(theirs);
        Assert.Equal(["11.0", "6.5", "12.0", "18.0", "23.5", "29.0"], LastTable.Compare!.Cells);

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Total", CombinedNumber: CombinedNumber));

        // After the copy this ROM's advance is on 1500 rpm too, adding 1, 1.5 and 2 there, as
        // theirs does. Worked out on the rpm as it was, it would add 2, 2.5 and 3 at 1500, and
        // the first row of the base would come out 9, 4 and 9.
        Assert.Null(LastError);
        Assert.Equal("same", InTheList("Sample Total").Compare);
        Assert.Equal(["11.0", "6.5", "12.0", "18.0", "23.5", "29.0"], LastTable.Cells);
        Assert.Equal(["1500", "2000"], LastTable.Y!.Labels);
        Assert.Equal(["10.0", "5.0", "10.0", "15.0", "20.0", "25.0"], await CellsOfAsync("Sample Timing"));
        RomTableMessage advance = await OpenAndGetAsync("Sample Advance");
        Assert.Equal(["1500", "2000"], advance.Y!.Labels);
        Assert.Equal(["1.00", "2.00", "3.00", "4.00"], advance.Cells);
    }

    [Fact]
    public async Task CopyingOntoThisTablesAxes_WorksOutTheirTotalsBetween_AndLeavesTheAxes()
    {
        await OpenTotalAsync();
        // Their loads are 0.5, 1.5 and 2.5, so their totals are 1, 7, 12 and 18, 24, 29 there.
        byte[] theirs = TestRom.Bytes();
        BinaryPrimitives.WriteSingleBigEndian(theirs.AsSpan(0xE4), 1.5f);
        BinaryPrimitives.WriteSingleBigEndian(theirs.AsSpan(0xE8), 2.5f);
        await CompareWithAsync(theirs);

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Total", Interpolate: true, CombinedNumber: CombinedNumber));

        // At loads 0.5, 1 and 1.5 their totals are 1, 4, 7 and 18, 21, 24.
        Assert.Null(LastError);
        Assert.Equal(["1.0", "4.0", "7.0", "18.0", "21.0", "24.0"], LastTable.Cells);
        Assert.Equal(["0.50", "1.00", "1.50"], LastTable.X!.Labels);
        Assert.Equal("From other.bin: Changed 4 values. Only Sample Timing was changed; the totals match at IAM 1.", LastState.Status);
    }

    [Fact]
    public async Task CellsWhereThePartsMultiplyByLessThanATenth_AreLeft_AndCounted()
    {
        // Sample Advance as a factor. This ROM's first advance cell is 0, so its first total is
        // the base times 0, and its second the base times 1 (half way to 2).
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [ { "name": "Sample Total", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "multiply" } ] } ] }
            """);
        byte[] mine = TestRom.Bytes();
        mine[0x2D0] = 0;
        await OpenTotalAsync(mine);
        // Theirs has its advance as it was, and a second base cell of 6: its totals start 0, 9.
        byte[] theirs = TestRom.Bytes();
        theirs[0x101] = 32;
        await CompareWithAsync(theirs);

        await _session.RunAsync(new RomCommand("rom.copyFromCompare", Table: "Sample Total", Part: "cells", Indexes: [0, 1], CombinedNumber: CombinedNumber));

        Assert.Null(LastError);
        Assert.Equal("From other.bin: Changed 1 value. Only Sample Timing was changed; the totals match theirs. 1 value couldn't be changed: the parts multiply it by less than 0.1 there.",
            LastState.Status);
        Assert.Equal(["0.0", "9.0"], LastTable.Cells.Take(2));
    }

    [Fact]
    public async Task ATotalTheBaseCantStore_GoesToTheNearestItCan()
    {
        // This ROM's last advance cell is 0, and their last base cell is the most it can be,
        // 117.5: their total there, 121.5, needs a base of 121.5 here.
        byte[] mine = TestRom.Bytes();
        mine[0x2D3] = 0;
        await OpenTotalAsync(mine);
        byte[] theirs = TestRom.Bytes();
        theirs[0x105] = 255;
        await CompareWithAsync(theirs);

        await _session.RunAsync(new RomCommand("rom.copyFromCompare", Table: "Sample Total", Part: "cells", Indexes: [5], CombinedNumber: CombinedNumber));

        Assert.Null(LastError);
        Assert.Equal("From other.bin: Changed 1 value. Only Sample Timing was changed; the totals match at IAM 1. 1 went as far as the ROM can store or the definition allows, and no further.",
            LastState.Status);
        Assert.Equal("117.5", (await CellsOfAsync("Sample Timing"))[5]);
    }

    [Fact]
    public async Task A16BitRom_CopiesFromA32BitOne_AtTheSameShareOfTheIam()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        _testRom.WriteDefinitions("other.json", romMemModel: "SH7058", id: "TEST0002");
        await OpenTotalAsync();
        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 8));
        byte[] theirs = TestRom.BytesWithId("TEST0002");
        theirs[0x2D3] = 20;
        await CompareWithAsync(theirs);

        await _session.RunAsync(new RomCommand("rom.copyFromCompare", Table: "Sample Total", Part: "cells", Indexes: [5], CombinedNumber: CombinedNumber));

        // Half their advance there is 2.5, so their total is 27.5; half this ROM's is 2.
        Assert.Null(LastError);
        Assert.Equal("From other.bin: Changed 1 value. Only Sample Timing was changed; the totals match at IAM 8.", LastState.Status);
        Assert.Equal("27.5", LastTable.Cells[5]);
        Assert.Equal("25.5", (await CellsOfAsync("Sample Timing"))[5]);
    }

    [Fact]
    public async Task UndoAfterAnExactCopy_PutsBackBothAxesAndEveryCell()
    {
        await OpenTotalAsync();
        byte[] theirs = WithABiggerAdvance();
        BinaryPrimitives.WriteSingleBigEndian(theirs.AsSpan(0xE4), 1.5f);
        BinaryPrimitives.WriteSingleBigEndian(theirs.AsSpan(0xE8), 2.5f);
        theirs[0x100] = 40;
        theirs[0x105] = 90;
        await CompareWithAsync(theirs);
        RomTableMessage timingBefore = await OpenAndGetAsync("Sample Timing");
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        IReadOnlyList<string> totalBefore = LastTable.Cells;
        IReadOnlyList<string> totalXBefore = LastTable.X!.Labels;

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Total", CombinedNumber: CombinedNumber));
        Assert.NotEqual(totalXBefore, LastTable.X!.Labels);
        Assert.True(LastState.CanUndo);
        await _session.RunAsync(new RomCommand("rom.undo"));

        RomTableMessage timingAfter = await OpenAndGetAsync("Sample Timing");
        Assert.Equal(timingBefore.Cells, timingAfter.Cells);
        Assert.Equal(timingBefore.X!.Labels, timingAfter.X!.Labels);
        Assert.Equal(timingBefore.Y?.Labels, timingAfter.Y?.Labels);
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        Assert.Equal(totalBefore, LastTable.Cells);
        Assert.Equal(totalXBefore, LastTable.X!.Labels);
        Assert.False(LastState.CanUndo);
    }

    [Fact]
    public async Task WhenTheOtherRomsPartsDiffer_TheTotalsMatchOnlyAtTheTypedIam()
    {
        await OpenTotalAsync();
        await CompareWithAsync(WithABiggerAdvance());
        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Total", CombinedNumber: CombinedNumber));
        Assert.Equal("same", InTheList("Sample Total").Compare);

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 0.5));

        Assert.Equal("differs", InTheList("Sample Total").Compare);

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 1));

        Assert.Equal("same", InTheList("Sample Total").Compare);
    }

    [Fact]
    public async Task CopyingATotal_LeavesTheOtherPartsTablesAsTheyWere_AxesIncluded()
    {
        await OpenTotalAsync();
        byte[] theirs = WithABiggerAdvance();
        // Their advance has its own axes, too.
        BinaryPrimitives.WriteSingleBigEndian(theirs.AsSpan(0x2D8), 0.25f);
        BinaryPrimitives.WriteSingleBigEndian(theirs.AsSpan(0x2DC), 2.5f);
        await CompareWithAsync(theirs);
        RomTableMessage before = await OpenAndGetAsync("Sample Advance");
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));

        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: "Sample Total", CombinedNumber: CombinedNumber));

        Assert.Null(LastError);
        RomTableMessage after = await OpenAndGetAsync("Sample Advance");
        Assert.Equal(before.Cells, after.Cells);
        Assert.Equal(before.X!.Labels, after.X!.Labels);
        Assert.Equal(before.Y!.Labels, after.Y!.Labels);
    }

    private async Task<RomTableMessage> OpenAndGetAsync(string table)
    {
        await _session.RunAsync(new RomCommand("rom.openTable", Table: table));
        return LastTable;
    }
}
