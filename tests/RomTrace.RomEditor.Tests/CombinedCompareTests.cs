namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Comparing a combined table with the other ROM's combined table of the same name.
/// </summary>
/// <remarks>
/// "Sample Total" is Sample Timing + Sample Advance × IAM. Sample Timing is 0, 5, 10 and 15,
/// 20, 25; Sample Advance adds 1, 1.5, 2 and 3, 3.5, 4 at those cells, so with all of the
/// advance the totals are 1, 6.5, 12 and 18, 23.5, 29.
/// </remarks>
public sealed class CombinedCompareTests : IDisposable
{
    private readonly TestRom _testRom = new();

    private static readonly Recipe Total =
        new("Sample Total", ["Sample Timing"], [new RecipePart(["Sample Advance"], PartWay.AddTimes, "IAM")]);

    private static readonly Dictionary<string, double> NothingTyped = [];

    public void Dispose() => _testRom.Dispose();

    private RomImage Mine() => _testRom.Open();

    private static CombinedTable Combined(RomImage rom, Recipe recipe) =>
        CombinedTableFinder.Make(rom, recipe, out _) ?? throw new InvalidOperationException("The test recipe should work out.");

    // The made-up ROM with some bytes changed, as the ROM to compare with, its combined tables
    // worked out from the recipes.
    private ComparedRom Other(Action<byte[]> change, params Recipe[] recipes)
    {
        byte[] bytes = TestRom.Bytes();
        change(bytes);
        return WorkedOut(new ThirtyTwoBitRom("other.bin", bytes, _testRom.Open(bytes).Tables), recipes);
    }

    // The made-up ROM with only some of its tables, as the ROM to compare with.
    private ComparedRom OtherWithTables(Func<TableDefinition, TableDefinition?> eachTable, params Recipe[] recipes)
    {
        var tables = new List<TableDefinition>();
        foreach (TableDefinition table in Mine().Tables)
        {
            TableDefinition? kept = eachTable(table);
            if (kept is not null)
            {
                tables.Add(kept);
            }
        }
        return WorkedOut(new ThirtyTwoBitRom("other.bin", TestRom.Bytes(), tables), recipes);
    }

    private static ComparedRom WorkedOut(RomImage rom, Recipe[] recipes)
    {
        var other = new ComparedRom(rom, "other.bin", "TEST0001", "a car");
        other.WorkOutCombinedTables(recipes);
        return other;
    }

    private static List<double> TotalsOf(RomImage rom, CombinedTable combined, IReadOnlyDictionary<string, double> typed) =>
        combined.Totals(rom, combined.ShownAs(rom, typed));

    [Fact]
    public void TheSameRom_HasTheSameCombinedTable()
    {
        RomImage mine = Mine();
        CombinedTable total = Combined(mine, Total);
        ComparedRom other = Other(bytes => { }, Total);

        Assert.Equal("same", other.StatusOfCombined(mine, total, NothingTyped));

        CompareTableInfo info = other.DescribeCombined(mine, total, TotalsOf(mine, total, NothingTyped), NothingTyped)!;
        Assert.Equal("other.bin", info.File);
        Assert.Equal(["1.0", "6.5", "12.0", "18.0", "23.5", "29.0"], info.Cells);
        Assert.Equal([1, 6.5, 12, 18, 23.5, 29], info.CellValues);
        Assert.Equal(["0.50", "1.00", "1.50"], info.XLabels);
        Assert.Equal(["1000", "2000"], info.YLabels);
        Assert.Equal(6, info.CellColours.Count);
        Assert.True(info.SameShape);
        Assert.True(info.SameAxes);
        Assert.Empty(info.Different);
        Assert.Null(info.State);
        Assert.Null(info.CombinedFrom);
    }

    [Fact]
    public void AChangedPart_MakesItDiffer_AndListsTheTotalsThatDo()
    {
        RomImage mine = Mine();
        CombinedTable total = Combined(mine, Total);
        // Sample Advance's last cell from 4 to 5 degrees: the bottom right total, 29, becomes 30,
        // and the one beside it, read halfway between 3 and the changed cell, 23.5 becomes 24.
        ComparedRom other = Other(bytes => bytes[0x2D3] = 20, Total);

        Assert.Equal("differs", other.StatusOfCombined(mine, total, NothingTyped));

        CompareTableInfo info = other.DescribeCombined(mine, total, TotalsOf(mine, total, NothingTyped), NothingTyped)!;
        Assert.Equal("30.0", info.Cells[5]);
        Assert.Equal([new DifferentValue("cells", 4, "24.0"), new DifferentValue("cells", 5, "30.0")], info.Different);
    }

    [Fact]
    public void AChangedBase_MakesItDifferToo()
    {
        RomImage mine = Mine();
        CombinedTable total = Combined(mine, Total);
        ComparedRom other = Other(bytes => bytes[0x104] = 64, Total); // base cell 4: 20 to 22 degrees

        Assert.Equal("differs", other.StatusOfCombined(mine, total, NothingTyped));
        CompareTableInfo info = other.DescribeCombined(mine, total, TotalsOf(mine, total, NothingTyped), NothingTyped)!;
        Assert.Equal([new DifferentValue("cells", 4, "25.5")], info.Different);
    }

    [Fact]
    public void ADifferentBaseAxis_MakesItDiffer_AndIsListed()
    {
        RomImage mine = Mine();
        CombinedTable total = Combined(mine, Total);
        // The base's second rpm from 2000 to 2200. The advance is read there at its own end,
        // so the totals don't change; only the axis does.
        ComparedRom other = Other(bytes => System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(0xF2), 1100), Total);

        Assert.Equal("differs", other.StatusOfCombined(mine, total, NothingTyped));
        CompareTableInfo info = other.DescribeCombined(mine, total, TotalsOf(mine, total, NothingTyped), NothingTyped)!;
        Assert.False(info.SameAxes);
        Assert.Contains(new DifferentValue("y", 1, "2200"), info.Different);
    }

    [Fact]
    public void BothAreWorkedOut_AtTheIamTypedIn()
    {
        RomImage mine = Mine();
        CombinedTable total = Combined(mine, Total);
        ComparedRom other = Other(bytes => bytes[0x2D3] = 20, Total); // last advance 5, not 4
        var halfIam = new Dictionary<string, double> { [TypedValueKeys.Iam] = 0.5 };

        CompareTableInfo info = other.DescribeCombined(mine, total, TotalsOf(mine, total, halfIam), halfIam)!;

        // 25 + 5 × 0.5 is 27.5; here, 25 + 4 × 0.5 is 27. Beside it, 20 + 4 × 0.5 is 22, not 21.75.
        Assert.Equal("27.5", info.Cells[5]);
        Assert.Equal("0.5", info.Cells[0]);
        Assert.Equal([new DifferentValue("cells", 4, "22.0"), new DifferentValue("cells", 5, "27.5")], info.Different);
    }

    [Fact]
    public void ABoxNotTypedIn_IsAtThisRomsStart_ForBoth()
    {
        // The other ROM's Sample Row is 5, 6, 7 instead of 1, 2, 3. If its Gear box started
        // anywhere but gear 1 too, the totals would be off by more than 4.
        var byGear = new Recipe("By Gear", ["Sample Timing"], [new RecipePart(["Sample Row"], PartWay.Add)]);
        RomImage mine = Mine();
        CombinedTable combined = Combined(mine, byGear);
        ComparedRom other = Other(bytes => { bytes[0x1C0] = 5; bytes[0x1C1] = 6; bytes[0x1C2] = 7; }, byGear);

        List<double> totals = other.TotalsOf(combined, other.FindCombined("By Gear")!, NothingTyped);

        Assert.Equal([5, 10, 15, 20, 25, 30], totals);
    }

    [Fact]
    public void ACombinedTableTheOtherRomCantWorkOut_IsMissing_WithWhy()
    {
        RomImage mine = Mine();
        CombinedTable total = Combined(mine, Total);
        ComparedRom other = OtherWithTables(table => table.Name == "Sample Advance" ? null : table, Total);

        Assert.Null(other.FindCombined("Sample Total"));
        Assert.Equal("missing", other.StatusOfCombined(mine, total, NothingTyped));
        Assert.Null(other.DescribeCombined(mine, total, TotalsOf(mine, total, NothingTyped), NothingTyped));
        Assert.Equal("other.bin can't work this out. It hasn't got Sample Advance.", other.WhyItCantWorkOut("Sample Total"));
    }

    [Fact]
    public void ARecipeThatWasntWorkedOut_HasNoReason_ButStillSaysSo()
    {
        ComparedRom other = Other(bytes => { });

        Assert.Equal("other.bin can't work this out.", other.WhyItCantWorkOut("Sample Total"));
    }

    [Fact]
    public void ItsCombinedTables_AreFoundIgnoringCapitals_AndReplacedWhenWorkedOutAgain()
    {
        ComparedRom other = Other(bytes => { }, Total);
        Assert.NotNull(other.FindCombined("SAMPLE total"));

        other.WorkOutCombinedTables([]);

        Assert.Null(other.FindCombined("Sample Total"));
        Assert.Empty(other.CombinedTables);
    }

    [Fact]
    public void WorkedOutFromOtherTables_ItSaysWhichItUsed()
    {
        // The recipe takes either advance; the other ROM only has it under another name.
        var total = new Recipe("Sample Total", ["Sample Timing"],
            [new RecipePart(["Sample Advance", "Other Advance"], PartWay.AddTimes, "IAM")]);
        RomImage mine = Mine();
        CombinedTable combined = Combined(mine, total);
        ComparedRom other = OtherWithTables(table => table.Name == "Sample Advance" ? table with { Name = "Other Advance" } : table, total);

        Assert.Equal("same", other.StatusOfCombined(mine, combined, NothingTyped));
        CompareTableInfo info = other.DescribeCombined(mine, combined, TotalsOf(mine, combined, NothingTyped), NothingTyped)!;
        Assert.Equal("Sample Timing and Other Advance", info.CombinedFrom);
    }

    [Fact]
    public void WorkedOutFromAnotherBaseTable_ItSaysWhichItUsed()
    {
        // The recipe takes either base; the other ROM only has it under another name.
        var total = new Recipe("Sample Total", ["Sample Timing", "Other Timing"],
            [new RecipePart(["Sample Advance"], PartWay.AddTimes, "IAM")]);
        RomImage mine = Mine();
        CombinedTable combined = Combined(mine, total);
        ComparedRom other = OtherWithTables(table => table.Name == "Sample Timing" ? table with { Name = "Other Timing" } : table, total);

        Assert.Equal("same", other.StatusOfCombined(mine, combined, NothingTyped));
        CompareTableInfo info = other.DescribeCombined(mine, combined, TotalsOf(mine, combined, NothingTyped), NothingTyped)!;
        Assert.Equal("Other Timing and Sample Advance", info.CombinedFrom);
    }

    [Fact]
    public void ABaseTableOfAnotherSize_Differs_AndIsShownInItsOwnSize()
    {
        // Only a base, no parts. The other ROM hasn't got Sample Timing, so its base is Sample
        // Row: 1, 2, 3 along gears 1, 2, 3, against Sample Timing's 3 by 2.
        var baseOnly = new Recipe("Base Only", ["Sample Timing", "Sample Row"], []);
        RomImage mine = Mine();
        CombinedTable combined = Combined(mine, baseOnly);
        ComparedRom other = OtherWithTables(table => table.Name == "Sample Timing" ? null : table, baseOnly);

        Assert.Equal("differs", other.StatusOfCombined(mine, combined, NothingTyped));
        CompareTableInfo info = other.DescribeCombined(mine, combined, TotalsOf(mine, combined, NothingTyped), NothingTyped)!;
        Assert.False(info.SameShape);
        Assert.False(info.SameAxes);
        Assert.Empty(info.Different);
        Assert.Equal(3, info.SizeX);
        Assert.Equal(1, info.SizeY);
        Assert.Equal(["1.0", "2.0", "3.0"], info.Cells);
        Assert.Equal(3, info.XLabels!.Count);
        Assert.Null(info.YLabels);
        Assert.Equal("Sample Row", info.CombinedFrom);
    }

    [Fact]
    public void TheirOwnBoxes_AreTheOnesThisRomsTableHasnt()
    {
        // This ROM adds Sample Scalar; the other hasn't got it, so it adds Sample Row, read at a gear.
        var plus = new Recipe("Plus", ["Sample Timing"], [new RecipePart(["Sample Scalar", "Sample Row"], PartWay.Add)]);
        RomImage mine = Mine();
        CombinedTable combined = Combined(mine, plus);
        ComparedRom other = OtherWithTables(table => table.Name == "Sample Scalar" ? null : table, plus);
        CombinedTable theirs = other.FindCombined("Plus")!;

        List<TypedValueInfo> boxes = CombinedTableText.TheirOwnBoxes(combined, theirs, NothingTyped, EcuKind.Unknown);

        Assert.Empty(combined.Boxes);
        Assert.Equal([new TypedValueInfo("axis:name:Gear:gear", "Gear", "gear", "Gear", 1, null, null)], boxes);
        Assert.Equal("Sample Timing and Sample Row", other.DescribeCombined(mine, combined, TotalsOf(mine, combined, NothingTyped), NothingTyped)!.CombinedFrom);
    }

    [Fact]
    public void AReasonForAnotherRom_IsAboutIt()
    {
        var withoutAdvance = new ThirtyTwoBitRom("other.bin", TestRom.Bytes(), Mine().Tables.Where(t => t.Name != "Sample Advance").ToList());

        CombinedTableFinder.Make(withoutAdvance, Total, out string? aboutIt, who: "It");
        CombinedTableFinder.Make(withoutAdvance, Total, out string? aboutThisRom);

        Assert.Equal("It hasn't got Sample Advance.", aboutIt);
        Assert.Equal("This ROM hasn't got Sample Advance.", aboutThisRom);
    }
}
