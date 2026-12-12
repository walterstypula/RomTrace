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
    private readonly string _recipesPath;
    private readonly RomSession _session;
    private readonly List<RomMessage> _sent = [];

    public CombinedTableSessionTests()
    {
        _testRom.Write("test.bin");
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

    // What a change to the combined table shown last is sent with.
    private int CombinedNumber => LastTable.CombinedNumber!.Value;

    // The IAM box of a table message, or null when it has none.
    private static TypedValueInfo? IamBox(RomTableMessage table) => table.TypedValues?.SingleOrDefault(value => value.Key == TypedValueKeys.Iam);

    // The IAM the table shown last is worked out with, on the ROM's own scale, or null.
    private double? Iam => IamOf(LastTable);

    // The top of the IAM's range on the table shown last, or null.
    private double? IamTop => IamBox(LastTable)?.Max;

    private static double? IamOf(RomTableMessage table) => IamBox(table)?.Value;

    private async Task OpenTotalAsync()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
    }

    [Fact]
    public async Task TheList_HasTheCombinedTable()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));

        RomTableInfo total = LastState.Tables.Single(t => t.Name == "Sample Total");
        Assert.Equal("Combined", total.Category);
        Assert.Equal("3D", total.Kind);
        Assert.False(total.Modified);
        Assert.True(total.Combined);
        Assert.Null(total.Unavailable);
        Assert.Equal("own", total.RecipeKind);
        Assert.Equal("Sample Total", total.Recipe!.Name);
        Assert.Equal(["Sample Timing"], total.Recipe.Base);
        RecipePartInfo part = Assert.Single(total.Recipe.Parts);
        Assert.Equal(["Sample Advance"], part.Tables);
        Assert.Equal("addTimes", part.Way);
        Assert.Equal("IAM", part.Times);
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
        Assert.Equal(1, IamOf(table));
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

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [1], Value: "10", CombinedNumber: CombinedNumber));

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
    public async Task IgnoringLimits_ChangingIt_GoesPastTheBaseTablesMax_AndSaysSo()
    {
        // Sample Timing gets a max of 30 degrees.
        string definition = Path.Combine(_testRom.DefinitionFolder, "sample.json");
        string json = File.ReadAllText(definition);
        string timingScaling = "\"units\": \"degrees\", \"expression\": \"(x*.5)-10\"";
        Assert.Contains(timingScaling, json);
        File.WriteAllText(definition, json.Replace(timingScaling, timingScaling + ", \"max\": 30"));
        var session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, recipesPath: _recipesPath,
            ignoreDefinitionLimits: () => true);
        session.Send += _sent.Add;
        await session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));

        // The total of 50 is 48.5 in Sample Timing, with 1.5 added.
        await session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [1], Value: "50", CombinedNumber: CombinedNumber));

        Assert.Null(LastError);
        Assert.Equal("50.0", LastTable.Cells[1]);
        Assert.EndsWith(" 1 value is past the definition's min or max.", LastState.Status);
        await session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        Assert.Equal("48.5", LastTable.Cells[1]);
    }

    [Fact]
    public async Task Pasting_GoesToTheBaseTableToo()
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.paste", Table: "Sample Total", Part: "cells", Indexes: [4], Rows: [["30", "31"]], CombinedNumber: CombinedNumber));

        Assert.Equal(["1.0", "6.5", "12.0", "18.0", "30.0", "31.0"], LastTable.Cells);
    }

    [Fact]
    public async Task MultiplyingBy1Point1Or0Point9_MakesTheTotal10PercentBiggerOrSmaller_ThroughTheBase()
    {
        await OpenTotalAsync();

        // A total of 29 (base 25 + advance 4) times 1.1 is 31.9, so a base of 27.9: the ROM
        // stores it to the nearest 0.5, 28, which makes the total 32.
        await _session.RunAsync(new RomCommand("rom.multiply", Table: "Sample Total", Part: "cells", Indexes: [5], Amount: 1.1, CombinedNumber: CombinedNumber));
        Assert.Null(LastError);
        Assert.Equal("32.0", LastTable.Cells[5]);

        // 18 (base 15 + advance 3) times 0.9 is 16.2, so a base of 13.2, stored as 13: a total of 16.
        await _session.RunAsync(new RomCommand("rom.multiply", Table: "Sample Total", Part: "cells", Indexes: [3], Amount: 0.9, CombinedNumber: CombinedNumber));
        Assert.Equal("16.0", LastTable.Cells[3]);

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        Assert.Equal(["0.0", "5.0", "10.0", "13.0", "20.0", "28.0"], LastTable.Cells);
        // The advance stays as it was.
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Advance"));
        Assert.Empty(LastTable.Changed);
    }

    [Fact]
    public async Task MultiplyingBy1_ChangesNothing()
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.multiply", Table: "Sample Total", Part: "cells", Indexes: [0, 1, 2, 3, 4, 5], Amount: 1, CombinedNumber: CombinedNumber));

        Assert.Null(LastError);
        Assert.StartsWith("Nothing changed", LastState.Status);
        Assert.False(LastState.Rom!.Unsaved);
    }

    [Fact]
    public async Task AddingAndStepping_MoveTheTotalByThatMuch()
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.add", Table: "Sample Total", Part: "cells", Indexes: [0], Amount: 2, CombinedNumber: CombinedNumber));
        Assert.Equal("3.0", LastTable.Cells[0]);

        // Sample Timing's small step is 0.2, less than the 0.5 a stored number moves it by, so
        // a step moves it one stored number.
        await _session.RunAsync(new RomCommand("rom.step", Table: "Sample Total", Part: "cells", Indexes: [0], Amount: 1, CombinedNumber: CombinedNumber));
        Assert.Equal("3.5", LastTable.Cells[0]);

        await _session.RunAsync(new RomCommand("rom.step", Table: "Sample Total", Part: "cells", Indexes: [0], Amount: -1, CombinedNumber: CombinedNumber));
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

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "x", Indexes: [0], Value: "0.6", CombinedNumber: CombinedNumber));

        Assert.Equal("These axes are Sample Timing's. Change them there.", LastError?.Text);
    }

    [Fact]
    public async Task SetTypedValue_ForTheIam_WorksTheTotalsOutAgain()
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 0.5));

        Assert.Equal(0.5, Iam);
        Assert.Equal(["0.5", "5.8", "11.0", "16.5", "21.8", "27.0"], LastTable.Cells);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.5)]
    [InlineData(double.NaN)]
    public async Task SetTypedValue_ForTheIam_OutsideZeroToOne_IsRefused(double iam)
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: iam));

        Assert.Equal("Couldn't change the value", LastError?.Title);
        Assert.Equal(1, Iam);
    }

    [Fact]
    public async Task SetTypedValue_ForTheIam_OutsideZeroToOne_WhenTheKindIsntKnown_SaysItsAShare()
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 8));

        Assert.Equal("The IAM goes from 0 to 1, as a share of the advance: 1 is all of it.", LastError?.Text);
        Assert.Equal(1, IamTop);
    }

    [Fact]
    public async Task OnA16BitEcu_TheIam_GoesFrom0To16_AndStartsAt16()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        await OpenTotalAsync();
        Assert.Equal(16, Iam);
        Assert.Equal(16, IamTop);

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 8));

        Assert.Null(LastError);
        Assert.Equal(8, Iam);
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
        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 8));

        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "other.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));

        Assert.Equal("32-bit", LastState.Rom!.EcuKind);
        Assert.Equal(0.5, Iam); // 8 of 16 is half the advance, not 8 times it
        Assert.Equal(["0.5", "5.8", "11.0", "16.5", "21.8", "27.0"], LastTable.Cells);

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 0.25));
        await OpenTotalAsync();

        Assert.Equal("16-bit", LastState.Rom!.EcuKind);
        Assert.Equal(4, Iam);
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
    public async Task SetTypedValue_ForTheIam_AtTheEndsOfTheRange_IsTaken(string? memModel, double iam)
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: memModel);
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: iam));

        Assert.Null(LastError);
        Assert.Equal(iam, Iam);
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
    public async Task SetTypedValue_ForTheIam_OutsideTheRange_IsRefused_AndChangesNothing(string? memModel, double iam, string expected)
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: memModel);
        await OpenTotalAsync();
        RomTableMessage before = LastTable;

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: iam));

        Assert.Equal("Couldn't change the value", LastError?.Title);
        Assert.Equal(expected, LastError?.Text);
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        Assert.Equal(IamOf(before), Iam);
        Assert.Equal(before.Cells, LastTable.Cells);
    }

    [Fact]
    public async Task OnA16BitEcu_AnIamOf0_ShowsTheBaseTableAlone()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 0));

        Assert.Equal(0, Iam);
        Assert.Equal(["0.0", "5.0", "10.0", "15.0", "20.0", "25.0"], LastTable.Cells);
    }

    [Fact]
    public async Task OnA16BitEcu_SetTypedValue_ForTheIam_SaysTheIamAsTyped()
    {
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 8));

        Assert.Equal("Combined tables are worked out with an IAM of 8.", LastState.Status);
    }

    [Fact]
    public async Task OnA16BitEcu_TypingIntoTheCombinedTable_UsesTheShare_NotTheNumberTyped()
    {
        // At an IAM of 8 of 16, half of the first cell's advance of 1 is added, so a total of
        // 10 needs a base of 9.5. Taking 8 as the multiplier would give 2 instead.
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        await OpenTotalAsync();
        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 8));

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [0], Value: "10", CombinedNumber: CombinedNumber));

        Assert.Null(LastError);
        Assert.Equal("10.0", LastTable.Cells[0]);
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        Assert.Equal("9.5", LastTable.Cells[0]);
    }

    [Fact]
    public async Task SetTypedValue_WithNoRomOpen_IsRefused()
    {
        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 0.5));

        Assert.Equal("Couldn't change the value", LastError?.Title);
        Assert.Equal("Open a ROM first.", LastError?.Text);
    }

    [Fact]
    public async Task SetTypedValue_ForAKeyNoCombinedTableHas_IsRefused()
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: "axis:name:Gear:gear", Amount: 3));

        Assert.Equal("None of this ROM's combined tables has a value called \"axis:name:Gear:gear\".", LastError?.Text);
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
        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 4.8));

        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "other.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        Assert.Equal(0.3, Iam);
        Assert.Equal(1, IamTop);

        await OpenTotalAsync();
        Assert.Equal(4.8, Iam);
    }

    [Fact]
    public async Task AnIamTypedOnA32BitRom_IsKept_WhenOneThatCantBeToldIsOpened()
    {
        _testRom.WriteDefinitions("other.json", romMemModel: "SH7058", id: "TEST0002");
        _testRom.Write("other.bin", TestRom.BytesWithId("TEST0002"));
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "other.bin")));
        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 0.25));

        await OpenTotalAsync(); // test.bin, whose definition has no memModel

        Assert.Null(LastState.Rom!.EcuKind);
        Assert.Equal(0.25, Iam);
        Assert.Equal(1, IamTop);
    }

    [Fact]
    public async Task ItsName_IsFoundIgnoringCapitals()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "sample TOTAL"));
        Assert.Null(LastError);
        Assert.Equal("Sample Total", LastTable.Name);
        Assert.Equal("Sample Total", LastState.OpenTable);

        await _session.RunAsync(new RomCommand("rom.set", Table: "SAMPLE total", Part: "cells", Indexes: [1], Value: "10", CombinedNumber: CombinedNumber));
        Assert.Null(LastError);
        Assert.Equal("10.0", LastTable.Cells[1]);
    }

    [Fact]
    public async Task AVersion2Recipe_WithPartsAddedAndAsAPercentage_IsListedAndShown()
    {
        // Sample Scalar is 3.25: added to Sample Total's totals, then 3.25% more of all of it.
        File.WriteAllText(_recipesPath, """
            {
              "formatVersion": 2,
              "stacks": [
                { "name": "Sample Total", "base": ["Sample Timing"], "parts": [
                  { "tables": ["Sample Advance"], "way": "addTimes", "times": "IAM" },
                  { "tables": ["Sample Scalar"], "way": "add" } ] },
                { "name": "Sample Percent", "base": ["Sample Timing"], "parts": [
                  { "tables": ["Sample Scalar"], "way": "percent" } ] }
              ]
            }
            """);

        await OpenTotalAsync();
        Assert.Equal(["4.3", "9.8", "15.3", "21.3", "26.8", "32.3"], LastTable.Cells);

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Percent"));
        double[] expected = [0, 5.1625, 10.325, 15.4875, 20.65, 25.8125];
        Assert.Equal(expected.Length, LastTable.CellValues.Count);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], LastTable.CellValues[i]!.Value, 10);
        }
        Assert.Contains(LastState.Tables, t => t.Name == "Sample Percent" && t.Category == "Combined");
    }

    [Fact]
    public async Task ARecipeThatNeedsATypedAxis_IsListed_AndShownWithABoxForIt()
    {
        // Sample Row goes by gear, which Sample Timing hasn't got an axis for. It adds 1, 2 and
        // 3 in gears 1, 2 and 3, so it does least in first.
        File.WriteAllText(_recipesPath, """
            {
              "formatVersion": 2,
              "stacks": [
                { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Sample Advance"] },
                { "name": "By Gear", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Row"], "way": "add" } ] }
              ]
            }
            """);

        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));

        Assert.Contains(LastState.Tables, t => t.Name == "Sample Total");
        Assert.Contains(LastState.Tables, t => t.Name == "By Gear" && t.Combined && t.Unavailable is null);

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "By Gear"));
        Assert.Equal([new TypedValueInfo("axis:name:Gear:gear", "Gear", "gear", "Gear", 1, null, null)], LastTable.TypedValues);
        Assert.Equal("Shown at Gear 1 gear.", LastTable.ShownAt);
        Assert.Equal(["1.0", "6.0", "11.0", "16.0", "21.0", "26.0"], LastTable.Cells);

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: "axis:name:Gear:gear", Amount: 2.5));
        Assert.Null(LastError);
        Assert.Equal("Combined tables are worked out with Gear 2.5 gear.", LastState.Status);
        Assert.Equal(["2.5", "7.5", "12.5", "17.5", "22.5", "27.5"], LastTable.Cells);
    }

    [Fact]
    public async Task TypingWhereAPartMultipliesBy0_LeavesThoseCells_AndSaysSo_AsOneUndoStep()
    {
        // Sample Advance as a factor. With its first cell made 0, Sample Total's first cell is
        // its base times 0, and its second cell (half way to the next advance cell, 2) is times 1.
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [ { "name": "Sample Total", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "multiply" } ] } ] }
            """);
        await OpenTotalAsync();
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Advance", Part: "cells", Indexes: [0], Value: "0"));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [0, 1], Value: "8", CombinedNumber: CombinedNumber));

        Assert.Null(LastError);
        Assert.Equal("Changed 1 value in Sample Timing. 1 value couldn't be changed: the parts multiply it by less than 0.1 there.", LastState.Status);
        Assert.Equal(["0.0", "8.0"], LastTable.Cells.Take(2));

        await _session.RunAsync(new RomCommand("rom.undo"));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        Assert.Equal(["0.0", "5.0"], LastTable.Cells.Take(2));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Advance"));
        Assert.Equal("0.00", LastTable.Cells[0]); // the change before it is still there
    }

    [Fact]
    public async Task MultiplyingWhereAPartMultipliesBy0_LeavesThoseCells_AndSaysSo()
    {
        // As above: the first cell is its base times 0, the second its base (5) times 1. So
        // multiplying both by 1.1 makes the second 5.5, and leaves the first.
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [ { "name": "Sample Total", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "multiply" } ] } ] }
            """);
        await OpenTotalAsync();
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Advance", Part: "cells", Indexes: [0], Value: "0"));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));

        await _session.RunAsync(new RomCommand("rom.multiply", Table: "Sample Total", Part: "cells", Indexes: [0, 1], Amount: 1.1, CombinedNumber: CombinedNumber));

        Assert.Null(LastError);
        Assert.Equal("Changed 1 value in Sample Timing. 1 value couldn't be changed: the parts multiply it by less than 0.1 there.", LastState.Status);
        Assert.Equal(["0.0", "5.5"], LastTable.Cells.Take(2));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        Assert.Equal(["0.0", "5.5"], LastTable.Cells.Take(2));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public async Task MultiplyingACombinedTable_BySomethingThatIsntANumber_IsRefused(double factor)
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.multiply", Table: "Sample Total", Part: "cells", Indexes: [0], Amount: factor, CombinedNumber: CombinedNumber));

        Assert.Equal("Multiply by a number, like 1.1 for 10% more.", LastError?.Text);
        Assert.False(LastState.Rom!.Unsaved);
    }

    [Fact]
    public async Task MultiplyingAnAxis_TakesAFactorToo()
    {
        await OpenTotalAsync();
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        string before = LastTable.X!.Labels[1];
        Assert.NotEqual(0, double.Parse(before, System.Globalization.CultureInfo.InvariantCulture)); // so doubling it shows

        // The base's axis, changed on the base table itself; 2 doubles it, not 2%.
        await _session.RunAsync(new RomCommand("rom.multiply", Table: "Sample Timing", Part: "x", Indexes: [1], Amount: 2));

        Assert.Null(LastError);
        Assert.Equal(double.Parse(before, System.Globalization.CultureInfo.InvariantCulture) * 2,
            double.Parse(LastTable.X!.Labels[1], System.Globalization.CultureInfo.InvariantCulture), 3);
    }

    [Fact]
    public async Task TypingWhereEveryPickedCellIsMultipliedBy0_ChangesNothing_AndSaysWhy()
    {
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [ { "name": "Sample Total", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "multiply" } ] } ] }
            """);
        await OpenTotalAsync();
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Advance", Part: "cells", Indexes: [0], Value: "0"));

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [0], Value: "8", CombinedNumber: CombinedNumber));

        Assert.Equal("Nothing changed. 1 value couldn't be changed: the parts multiply it by less than 0.1 there.", LastState.Status);
    }

    // Each value is within a millionth of the one expected.
    private static void AssertCloseTo(double[] expected, IReadOnlyList<double?> values)
    {
        Assert.Equal(expected.Length, values.Count);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], values[i]!.Value, 6);
        }
    }

    [Fact]
    public async Task OnA16BitEcu_AnIamPartThenAPercentPart_TakesTheIamAsAShareOf16_ThenAddsThePercentage()
    {
        // (base + advance × IAM ÷ 16) × (1 + Sample Scalar's 3.25 / 100). The IAM's name is in
        // other capitals, so it must still be found as the IAM.
        _testRom.WriteDefinitions("sample.json", romMemModel: "68HC16Y5");
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [ { "name": "Sample Mix", "base": ["Sample Timing"], "parts": [
              { "tables": ["Sample Advance"], "way": "addTimes", "times": "Iam" },
              { "tables": ["Sample Scalar"], "way": "percent" } ] } ] }
            """);
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Mix"));

        // At an IAM of 16, all of the advance: 1, 6.5, 12, 18, 23.5, 29, then 3.25% more.
        Assert.Equal(16, Iam);
        AssertCloseTo([1.0325, 6.71125, 12.39, 18.585, 24.26375, 29.9425], LastTable.CellValues);

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 8));
        Assert.Null(LastError);
        Assert.Equal(8, Iam);
        AssertCloseTo([0.51625, 5.936875, 11.3575, 17.03625, 22.456875, 27.8775], LastTable.CellValues);

        // A total of 10.84125 in the first cell is (10 + 1 × 8 ÷ 16) × 1.0325: a base of 10.
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Mix", Part: "cells", Indexes: [0], Value: "10.84125", CombinedNumber: CombinedNumber));
        Assert.Null(LastError);
        Assert.Equal(10.84125, LastTable.CellValues[0]!.Value, 6);
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        Assert.Equal("10.0", LastTable.Cells[0]);
    }

    [Fact]
    public async Task TypingATotal_ThroughPercentAndMultiplyParts_ReadsBackAsTyped_AndUndoPutsItBackExactly()
    {
        // Sample Timing, 3.25% more (Sample Scalar), then times Sample Advance. Cell 1's advance
        // is 1.5, so it's shown as its base × 1.0325 × 1.5 = base × 1.54875: 5 is 7.74375.
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [ { "name": "Sample Mix", "base": ["Sample Timing"], "parts": [
              { "tables": ["Sample Scalar"], "way": "percent" },
              { "tables": ["Sample Advance"], "way": "multiply" } ] } ] }
            """);
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Mix"));
        List<double?> before = [.. LastTable.CellValues];
        Assert.Equal(7.74375, before[1]!.Value, 10);

        // 12.39 ÷ 1.54875 is a base of 8, which Sample Timing can store exactly.
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Mix", Part: "cells", Indexes: [1], Value: "12.39", CombinedNumber: CombinedNumber));

        Assert.Null(LastError);
        Assert.Equal("Changed 1 value in Sample Timing.", LastState.Status);
        Assert.Equal(12.39, LastTable.CellValues[1]!.Value, 10);
        Assert.Equal("12.4", LastTable.Cells[1]);
        Assert.Equal([new ChangedValue("cells", 1, "7.7")], LastTable.Changed); // what the total was
        Assert.True(LastState.Tables.Single(t => t.Name == "Sample Mix").Modified);

        await _session.RunAsync(new RomCommand("rom.undo"));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Mix"));
        Assert.Equal(before, LastTable.CellValues);
        Assert.Empty(LastTable.Changed);
        Assert.False(LastState.Tables.Single(t => t.Name == "Sample Mix").Modified);

        // The parts were never changed.
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Timing"));
        Assert.Equal("5.0", LastTable.Cells[1]);
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Scalar"));
        Assert.Equal("3.25", LastTable.Cells[0]);
    }

    [Fact]
    public async Task ChangingAPercentPart_MarksTheCombinedTableModified_AndChangesItsTotals()
    {
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [ { "name": "Sample Percent", "base": ["Sample Timing"], "parts": [
              { "tables": ["Sample Scalar"], "way": "percent" } ] } ] }
            """);
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));
        Assert.False(LastState.Tables.Single(t => t.Name == "Sample Percent").Modified);

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Scalar", Part: "cells", Indexes: [0], Value: "50"));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Percent"));

        Assert.True(LastState.Tables.Single(t => t.Name == "Sample Percent").Modified);
        Assert.Equal(["0.0", "7.5", "15.0", "22.5", "30.0", "37.5"], LastTable.Cells);
    }

    [Fact]
    public async Task ARecipeTimesAValueOtherThanTheIam_StartsAt1_AndTakesAnyNumber()
    {
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [
              { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Sample Advance"] },
              { "name": "By Boost", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "addTimes", "times": "Boost" } ] } ] }
            """);
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "By Boost"));
        Assert.Equal([new TypedValueInfo("value:Boost", "Boost", "", "Boost", 1, null, null)], LastTable.TypedValues);
        Assert.Equal(["1.0", "6.5", "12.0", "18.0", "23.5", "29.0"], LastTable.Cells);

        // Far outside anything the IAM could be: only the IAM has a range.
        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: "VALUE:boost", Amount: -2));
        Assert.Null(LastError);
        Assert.Equal(-2, LastTable.TypedValues![0].Value);
        Assert.Equal(["-2.0", "2.0", "6.0", "9.0", "13.0", "17.0"], LastTable.Cells);
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        Assert.Equal(1, Iam); // a value of its own
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public async Task AValueOtherThanTheIam_ThatIsntFinite_IsRefused(double amount)
    {
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [
              { "name": "By Boost", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "addTimes", "times": "Boost" } ] } ] }
            """);
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));
        await _session.RunAsync(new RomCommand("rom.openTable", Table: "By Boost"));

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: "value:Boost", Amount: amount));

        Assert.Equal("Couldn't change the value", LastError?.Title);
        Assert.Equal("Boost needs a number.", LastError?.Text);
        Assert.Equal(1, LastTable.TypedValues![0].Value);
    }

    [Fact]
    public async Task ACombinedTableWithNoPartByTheIam_HasNoIam_ButTheIamCanStillBeSet()
    {
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [
              { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Sample Advance"] },
              { "name": "Sample Plus", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "add" } ] } ] }
            """);
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Plus"));
        Assert.True(LastTable.Combined);
        Assert.Null(Iam);
        Assert.Null(IamTop);

        await _session.RunAsync(new RomCommand("rom.setTypedValue", Key: TypedValueKeys.Iam, Amount: 0.5));
        Assert.Null(LastError);
        Assert.Null(Iam);
        Assert.Equal(["1.0", "6.5", "12.0", "18.0", "23.5", "29.0"], LastTable.Cells); // the IAM changes nothing here

        await _session.RunAsync(new RomCommand("rom.openTable", Table: "Sample Total"));
        Assert.Equal(0.5, Iam);
        Assert.Equal(1, IamTop);
    }

    [Fact]
    public async Task TypingIntoACombinedTable_SaysWhichTableChanged()
    {
        await OpenTotalAsync();

        await _session.RunAsync(new RomCommand("rom.paste", Table: "Sample Total", Part: "cells", Indexes: [4], Rows: [["30", "31"]], CombinedNumber: CombinedNumber));

        Assert.Equal("Changed 2 values in Sample Timing, at IAM 1.", LastState.Status);
    }

    [Fact]
    public async Task TypingIntoATableOfItsOwn_DoesntNameIt()
    {
        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0, 1], Value: "3"));

        Assert.Equal("Changed 2 values.", LastState.Status);
    }

    [Fact]
    public async Task TypingWhereSeveralCellsAreUnreachable_SaysHowMany_InThePlural()
    {
        // Sample Advance as a factor, with its first two cells made 0: Sample Total's cells at
        // loads 0.5 and 1.5 are then times 0, and the one between them too.
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 2, "stacks": [ { "name": "Sample Total", "base": ["Sample Timing"], "parts": [ { "tables": ["Sample Advance"], "way": "multiply" } ] } ] }
            """);
        await OpenTotalAsync();
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Advance", Part: "cells", Indexes: [0, 1], Value: "0"));

        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [0, 1, 2, 3], Value: "8", CombinedNumber: CombinedNumber));

        Assert.Equal("Changed 1 value in Sample Timing. 3 values couldn't be changed: the parts multiply them by less than 0.1 there.", LastState.Status);
    }

    [Fact]
    public async Task ARecipeFileFromANewerRomTrace_ShowsOnlyTheBuiltInOnes_AndSaysSo()
    {
        File.WriteAllText(_recipesPath, """
            { "formatVersion": 3, "stacks": [ { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Sample Advance"] } ] }
            """);

        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));

        Assert.Null(LastError);
        Assert.Contains("was written by a newer RomTrace (format version 3), so only the built-in combined tables are shown.", LastState.Status);
        Assert.DoesNotContain(LastState.Tables, t => t.Category == "Combined");
    }

    [Fact]
    public async Task ARecipeFileThatIsntRight_StillOpensTheRom_AndSaysSo()
    {
        File.WriteAllText(_recipesPath, "{ not json");

        await _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));

        Assert.Null(LastError);
        Assert.Equal("test.bin", LastState.Rom!.File);
        Assert.Contains("Your own combined tables couldn't be read:", LastState.Status);
        Assert.DoesNotContain(LastState.Tables, t => t.Category == "Combined");
    }
}
