namespace SsmLogger.RomEditor.Tests;

/// <summary>
/// Combined tables: Sample Timing as the base, with Sample Advance added on top.
/// </summary>
/// <remarks>
/// Sample Timing's cells are 0, 5, 10 and 15, 20, 25, at loads 0.5, 1.0 and 1.5 and at 1000 and
/// 2000 rpm. Sample Advance is 1, 2 and 3, 4 at loads 0.5 and 1.5, at the same speeds. So at
/// Sample Timing's cells it adds 1, 1.5, 2 and 3, 3.5, 4.
/// </remarks>
public sealed class CombinedTableTests : IDisposable
{
    private readonly TestRom _testRom = new();

    public void Dispose() => _testRom.Dispose();

    private static readonly TableStack SampleStack = new("Sample Total", ["Sample Timing"], ["Sample Advance"]);

    private CombinedTable SampleTotal(RomImage rom) => CombinedTable.FindAll(rom, [SampleStack], out _).Single();

    // The path of a table-stacks.json with this text, in the test's own folder.
    private string StacksFile(string json)
    {
        string path = Path.Combine(_testRom.Folder, TableStacks.FileName);
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void AddedValues_AreTheAdvance_AtTheBaseTablesAxisValues_TimesTheIam()
    {
        RomImage rom = _testRom.Open();
        CombinedTable total = SampleTotal(rom);

        Assert.Equal([1, 1.5, 2, 3, 3.5, 4], total.AddedValues(rom, iam: 1));
        Assert.Equal([0.5, 0.75, 1, 1.5, 1.75, 2], total.AddedValues(rom, iam: 0.5));
        Assert.Equal([1, 6.5, 12, 18, 23.5, 29], total.Totals(rom, total.AddedValues(rom, iam: 1)));
    }

    [Fact]
    public void AnAdvanceTableOneRowTall_GoesByTheBaseAxisThatMeasuresTheSame()
    {
        // A 2D advance by engine speed: Sample Advance's first two cells, 1 and 2, on its speed
        // axis, 1000 and 2000 rpm. Its one axis is across the top, but Sample Timing's speeds
        // are down the side, so each of its rows gets one value all along.
        RomImage withSampleAdvance = _testRom.Open();
        TableDefinition sampleAdvance = withSampleAdvance.FindTable("Sample Advance")!;
        var bySpeed = new TableDefinition
        {
            Name = "Advance By Speed",
            Category = "Timing",
            Kind = TableKind.Table2D,
            SizeX = 2,
            Cells = sampleAdvance.Cells! with { Count = 2 },
            XAxis = sampleAdvance.YAxis,
        };
        var rom = new RomImage("test.bin", TestRom.Bytes(), [.. withSampleAdvance.Tables, bySpeed]);

        CombinedTable total = CombinedTable.FindAll(rom, [new TableStack("Total", ["Sample Timing"], ["Advance By Speed"])], out _).Single();

        Assert.Equal([1, 1, 1, 2, 2, 2], total.AddedValues(rom, iam: 1));
    }

    [Fact]
    public void AnAdvanceTableWithItsAxesTheOtherWayRound_IsLinedUpByWhatTheyMeasure()
    {
        // Sample Advance with speed across the top and load down the side. Its cells, 1, 2 and
        // 3, 4, are now 1 at 1000 rpm and load 0.5, 2 at 2000 rpm and load 0.5, and so on.
        RomImage withSampleAdvance = _testRom.Open();
        TableDefinition sampleAdvance = withSampleAdvance.FindTable("Sample Advance")!;
        TableDefinition swapped = sampleAdvance with { Name = "Swapped", XAxis = sampleAdvance.YAxis, YAxis = sampleAdvance.XAxis };
        var rom = new RomImage("test.bin", TestRom.Bytes(), [.. withSampleAdvance.Tables, swapped]);

        CombinedTable total = CombinedTable.FindAll(rom, [new TableStack("Total", ["Sample Timing"], ["Swapped"])], out _).Single();

        Assert.Equal([1, 2, 3, 2, 3, 4], total.AddedValues(rom, iam: 1));
    }

    [Fact]
    public void FindAll_UsesTheFirstNameTheRomHas()
    {
        RomImage rom = _testRom.Open();
        var stack = new TableStack("Sample Total", ["Not In This Rom", "Sample Timing"], ["Nope", "Sample Advance"]);

        CombinedTable total = CombinedTable.FindAll(rom, [stack], out _).Single();

        Assert.Equal("Sample Timing", total.Base.Name);
        Assert.Equal("Sample Advance", total.Advance.Name);
    }

    [Fact]
    public void FindAll_LeavesOutRecipesItCantMake()
    {
        RomImage rom = _testRom.Open();
        TableStack[] stacks =
        [
            new("No Base", ["Nope"], ["Sample Advance"]),
            new("No Advance", ["Sample Timing"], ["Nope"]),
            new("A Switch", ["Sample Timing"], ["sample switch"]),
            new("Sample Limit", ["Sample Timing"], ["Sample Advance"]), // the ROM has a table called that
            new("Itself", ["Sample Timing"], ["Sample Timing"]),
            new("By Gear", ["Sample Timing"], ["Sample Row"]),         // Sample Timing has no gear axis to line it up by
            new("Fixed Labels", ["Sample Timing"], ["Sample Limit"]),  // its axis has labels, not values
        ];

        Assert.Empty(CombinedTable.FindAll(rom, stacks, out List<string> leftOut));

        // Why each was left out, for the log. Not for the two whose tables the ROM hasn't got.
        Assert.Equal(
        [
            "A Switch: a switch has no values to add up.",
            "Sample Limit: the ROM has a table of its own called that.",
            "Itself: its base and advance are the same table.",
            "By Gear: Sample Row's axes can't be matched with Sample Timing's. Each needs values stored in the ROM, not fixed labels, and the same logged value or name as one of them.",
            "Fixed Labels: Sample Limit's axes can't be matched with Sample Timing's. Each needs values stored in the ROM, not fixed labels, and the same logged value or name as one of them.",
        ], leftOut);
    }

    [Fact]
    public void ChangingTheTotal_ChangesTheBase_SoTheTotalIsWhatWasAskedFor()
    {
        RomImage rom = _testRom.Open();
        CombinedTable total = SampleTotal(rom);
        List<double> added = total.AddedValues(rom, iam: 1);

        // Cell 1 adds 1.5, so a total of 10 needs a base of 8.5.
        ValueEditor.Set(rom, total.Base.Cells!, [1], 10, added);
        Assert.Equal(8.5, rom.ReadValue(total.Base.Cells!, 1));
        Assert.Equal(10, total.Totals(rom, total.AddedValues(rom, iam: 1))[1]);

        // Doubling cell 0's total of 1 makes it 2: a base of 1.
        ValueEditor.MultiplyPercent(rom, total.Base.Cells!, [0], 200, added);
        Assert.Equal(1, rom.ReadValue(total.Base.Cells!, 0));

        // The advance stays as it was.
        Assert.Equal([1, 2, 3, 4], rom.ReadAllValues(total.Advance.Cells!));
    }

    [Fact]
    public void Load_WithNoFile_GivesTheBuiltInRecipes()
    {
        Assert.Equal(TableStacks.BuiltIn, TableStacks.Load(null));
        Assert.Equal(TableStacks.BuiltIn, TableStacks.Load(Path.Combine(_testRom.Folder, "not-there.json")));
    }

    [Fact]
    public void Load_AddsTheUsersRecipes_AndOneNamedLikeABuiltInOneIsUsedInstead()
    {
        string path = StacksFile("""
            {
              "stacks": [
                { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Sample Advance"] },
                { "name": "Total Timing Cruise", "base": ["My Base"], "advance": ["My Advance"] }
              ]
            }
            """);

        List<TableStack> stacks = TableStacks.Load(path);

        Assert.Equal(TableStacks.BuiltIn.Count + 1, stacks.Count);
        Assert.Equal(["Sample Timing"], stacks.Single(s => s.Name == "Sample Total").Base);
        Assert.Equal(["My Base"], stacks.Single(s => s.Name == "Total Timing Cruise").Base);
    }

    [Theory]
    [InlineData("""{ "stacks": [ { "name": "No Advance", "base": ["Sample Timing"] } ] }""")]
    [InlineData("""{ "stacks": [ { "base": ["Sample Timing"], "advance": ["Sample Advance"] } ] }""")]
    [InlineData("""{ "stacks": [ null ] }""")]
    [InlineData("""{ "stacks": [""")]
    public void Load_AFileThatIsntRight_SaysSo(string json)
    {
        string path = StacksFile(json);

        var error = Assert.Throws<InvalidDataException>(() => TableStacks.Load(path));
        Assert.Contains(path, error.Message);
    }
}
