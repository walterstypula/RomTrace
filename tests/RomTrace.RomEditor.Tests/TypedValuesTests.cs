namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Values typed in above a combined table's grid: their keys, which parts share a box, where
/// each box starts, and reading a part at one. On made-up ROMs of float tables.
/// </summary>
public sealed class TypedValuesTests
{
    private static readonly Dictionary<string, double> NothingTyped = new();

    private static Recipe Recipe(string baseTable, params RecipePart[] parts) => new("Total", [baseTable], [.. parts]);

    private static RecipePart Part(string table, PartWay way, string? times = null) => new([table], way, times);

    private static CombinedTable Make(RomImage rom, Recipe recipe)
    {
        List<CombinedTable> found = CombinedTableFinder.FindAll(rom, [recipe], out List<UnavailableCombinedTable> unavailable);
        Assert.Empty(unavailable);
        return Assert.Single(found);
    }

    private static List<double> Totals(RomImage rom, CombinedTable table, Dictionary<string, double>? typed = null) =>
        table.Totals(rom, table.ShownAs(rom, typed ?? NothingTyped));

    // A base of two loads, 10 and 20, following logged value P1.
    private static FloatRomBuilder WithBase()
    {
        var rom = new FloatRomBuilder();
        rom.Table("Base", 2, 1, [10, 20], rom.Axis("Engine Load", "P1", "g/rev", 0.5, 1.5));
        return rom;
    }

    [Theory]
    [InlineData("IAM", "value:IAM")]
    [InlineData(" iam ", "value:IAM")]
    [InlineData("Boost", "value:Boost")]
    [InlineData(" Boost ", "value:Boost")]
    public void AValuesKey_IsItsName_AndTheIamsIsAlwaysTheSame(string name, string key)
    {
        Assert.Equal(key, TypedValueKeys.ForValue(name));
    }

    [Fact]
    public void AnAxisFollowingALoggedValue_IsKeptByThatAndItsUnits()
    {
        Assert.Equal("axis:log:P99:C", TypedValueKeys.ForAxis(new Axis("Coolant Temp", " P99 ", " C ", null, ["20", "90"])));
    }

    [Fact]
    public void AnAxisFollowingNoLoggedValue_IsKeptByItsNameAndUnits()
    {
        Assert.Equal("axis:name:Coolant:C", TypedValueKeys.ForAxis(new Axis(" Coolant ", null, "C", null, ["20", "90"])));
        Assert.True(TypedValueKeys.Same("axis:name:Coolant:C", "AXIS:NAME:coolant:c"));
    }

    [Fact]
    public void APartWithAnAxisTheBaseHasntGot_GetsABox_AndIsReadAtIt()
    {
        // 4 when cold, 0 when warm.
        FloatRomBuilder builder = WithBase();
        builder.Table("Coolant Comp", 3, 1, [4, 2, 0], builder.Axis("Coolant", "P99", "C", 0, 40, 90));
        RomImage rom = builder.Build();

        CombinedTable total = Make(rom, Recipe("Base", Part("Coolant Comp", PartWay.Add)));

        Assert.Equal([new TypedBox("axis:log:P99:C", "Coolant", "C", 90)], total.Boxes);
        Assert.Equal([10, 20], Totals(rom, total)); // at its start, 90, it adds nothing
        Assert.Equal([12, 22], Totals(rom, total, new() { ["axis:log:P99:C"] = 40 }));
        Assert.Equal([13, 23], Totals(rom, total, new() { ["AXIS:LOG:p99:c"] = 20 })); // half way from 4 to 2, whatever the capitals
    }

    [Theory]
    [InlineData(-40, 14)] // past the cold end: the cold end's value
    [InlineData(150, 10)] // past the warm end: the warm end's
    public void PastEitherEndOfATypedAxis_TheEndsValueIsUsed(double coolant, double total)
    {
        FloatRomBuilder builder = WithBase();
        builder.Table("Coolant Comp", 3, 1, [4, 2, 0], builder.Axis("Coolant", "P99", "C", 0, 40, 90));
        RomImage rom = builder.Build();
        CombinedTable combined = Make(rom, Recipe("Base", Part("Coolant Comp", PartWay.Add)));

        Assert.Equal(total, Totals(rom, combined, new() { ["axis:log:P99:C"] = coolant })[0]);
        Assert.Equal(["Coolant Comp's Coolant axis (0 to 90)"], combined.AxesPastTheirEnds(rom, "axis:log:P99:C", coolant));
        Assert.Empty(combined.AxesPastTheirEnds(rom, "axis:log:P99:C", 40));
    }

    [Fact]
    public void TwoPartsFollowingTheSameThing_ShareABox_AndTheIamIsOneBox()
    {
        FloatRomBuilder builder = WithBase();
        builder.Table("Coolant Add", 2, 1, [1, 0], builder.Axis("Coolant", "P99", "C", 0, 90));
        builder.Table("Coolant Pct", 2, 1, [5, 0], builder.Axis("Water Temp", "P99", "C", 0, 90));
        builder.Table("Advance A", 1);
        builder.Table("Advance B", 2);
        RomImage rom = builder.Build();

        CombinedTable total = Make(rom, Recipe("Base",
            Part("Advance A", PartWay.AddTimes, "IAM"),
            Part("Coolant Add", PartWay.Add),
            Part("Coolant Pct", PartWay.Percent),
            Part("Advance B", PartWay.AddTimes, "iam")));

        Assert.Equal(["value:IAM", "axis:log:P99:C"], total.Boxes.Select(box => box.Key));
        Assert.Equal("IAM", total.Boxes[0].Name);
    }

    [Fact]
    public void TheSameThingInOtherUnits_GetsABoxOfItsOwn()
    {
        FloatRomBuilder builder = WithBase();
        builder.Table("Coolant C", 2, 1, [1, 0], builder.Axis("Coolant", null, "C", 0, 90));
        builder.Table("Coolant F", 2, 1, [1, 0], builder.Axis("Coolant", null, "F", 32, 194));
        RomImage rom = builder.Build();

        CombinedTable total = Make(rom, Recipe("Base", Part("Coolant C", PartWay.Add), Part("Coolant F", PartWay.Add)));

        Assert.Equal(["axis:name:Coolant:C", "axis:name:Coolant:F"], total.Boxes.Select(box => box.Key));
    }

    [Theory]
    [InlineData(PartWay.Add, new double[] { 5, 1, 3 }, 40)]          // nearest 0
    [InlineData(PartWay.Percent, new double[] { -2, 3, -0.5 }, 90)]  // nearest 0, from below
    [InlineData(PartWay.Multiply, new double[] { 1.25, 1, 0.5 }, 40)] // nearest 1
    [InlineData(PartWay.Add, new double[] { 2, 0, 0 }, 90)]          // a tie: the highest label
    [InlineData(PartWay.Multiply, new double[] { 1, 1, 1 }, 90)]     // doing nothing all along: the highest label
    public void ABoxStarts_WhereItsPartDoesLeast(PartWay way, double[] cells, double start)
    {
        FloatRomBuilder builder = WithBase();
        builder.Table("Comp", 3, 1, cells, builder.Axis("Coolant", null, "C", 0, 40, 90));
        RomImage rom = builder.Build();

        CombinedTable total = Make(rom, Recipe("Base", Part("Comp", way)));

        Assert.Equal(start, total.Boxes.Single().Start);
    }

    [Fact]
    public void OnATie_TheHighestLabelIsPicked_EvenOnAnAxisThatGoesDown()
    {
        FloatRomBuilder builder = WithBase();
        builder.Table("Comp", 3, 1, [0, 0, 3], builder.Axis("Coolant", null, "C", 90, 40, 0));
        RomImage rom = builder.Build();

        Assert.Equal(90, Make(rom, Recipe("Base", Part("Comp", PartWay.Add))).Boxes.Single().Start);
    }

    [Fact]
    public void ATypedAxis_LooksAtEveryCellAlongItsOtherAxis()
    {
        // Coolant across, load (matched with the base) down. At 0 C the cells are 1 and 1, at
        // 90 C 0 and 3: the 3 is the biggest of all, so 0 C is where it does least.
        FloatRomBuilder builder = WithBase();
        builder.Table("Comp", 2, 2, [1, 0, 1, 3],
            builder.Axis("Coolant", null, "C", 0, 90),
            builder.Axis("Engine Load", "P1", "g/rev", 0.5, 1.5));
        RomImage rom = builder.Build();

        CombinedTable total = Make(rom, Recipe("Base", Part("Comp", PartWay.Add)));

        Assert.Equal(0, total.Boxes.Single().Start);
    }

    [Fact]
    public void TwoTypedAxes_TheOneAcrossStartsFirst_ThenTheOneDownAtIt()
    {
        // Coolant across, gear down. Row by row (a row for each gear):
        //   gear 1: 3, 2
        //   gear 2: 0, 1
        //   gear 3: 5, 1
        // Across, the biggest at 0 C is 5 and at 90 C is 2, so 90 C. Then down, at 90 C: 2, 1
        // and 1, a tie between gears 2 and 3, so gear 3.
        FloatRomBuilder builder = WithBase();
        builder.Table("Comp", 2, 3, [3, 2, 0, 1, 5, 1],
            builder.Axis("Coolant", null, "C", 0, 90),
            builder.Axis("Gear", null, "gear", 1, 2, 3));
        RomImage rom = builder.Build();

        CombinedTable total = Make(rom, Recipe("Base", Part("Comp", PartWay.Add)));

        Assert.Equal([new TypedBox("axis:name:Coolant:C", "Coolant", "C", 90), new TypedBox("axis:name:Gear:gear", "Gear", "gear", 3)], total.Boxes);
        Assert.Equal([11, 21], Totals(rom, total));
    }

    [Fact]
    public void ABoxSharedByTwoParts_StartsWhereTheFirstPartListedSays()
    {
        // One does least warm, the other cold.
        FloatRomBuilder builder = WithBase();
        builder.Table("Warm Is Least", 2, 1, [4, 0], builder.Axis("Coolant", null, "C", 0, 90));
        builder.Table("Cold Is Least", 2, 1, [0, 4], builder.Axis("Coolant", null, "C", 0, 90));
        RomImage rom = builder.Build();

        CombinedTable warmFirst = Make(rom, Recipe("Base", Part("Warm Is Least", PartWay.Add), Part("Cold Is Least", PartWay.Add)));
        CombinedTable coldFirst = Make(rom, Recipe("Base", Part("Cold Is Least", PartWay.Add), Part("Warm Is Least", PartWay.Add)));

        Assert.Equal(90, warmFirst.Boxes.Single().Start);
        Assert.Equal(0, coldFirst.Boxes.Single().Start);
    }

    [Fact]
    public void ABoxSharedWithAnEarlierPart_IsUsedForTheOtherAxisToo()
    {
        // The first part starts coolant at 0. The second has coolant across and gear down, so
        // its gear starts where it does least at 0 C: gear 2 (cells 9 and 0 there).
        FloatRomBuilder builder = WithBase();
        builder.Table("Cold Is Least", 2, 1, [0, 4], builder.Axis("Coolant", null, "C", 0, 90));
        builder.Table("By Gear", 2, 2, [9, 0, 0, 7],
            builder.Axis("Coolant", null, "C", 0, 90),
            builder.Axis("Gear", null, "gear", 1, 2));
        RomImage rom = builder.Build();

        CombinedTable total = Make(rom, Recipe("Base", Part("Cold Is Least", PartWay.Add), Part("By Gear", PartWay.Add)));

        Assert.Equal([0, 2], total.Boxes.Select(box => box.Start));
    }

    [Fact]
    public void AnIamPart_StartsAtAllOfTheAdvance_AndAnyOtherValueAt1()
    {
        FloatRomBuilder builder = WithBase();
        builder.Table("Advance", 4);
        builder.Table("Boost Comp", 2);
        RomImage rom = builder.Build();

        CombinedTable total = Make(rom, Recipe("Base", Part("Advance", PartWay.AddTimes, "IAM"), Part("Boost Comp", PartWay.AddTimes, "Boost")));

        Assert.Equal([new TypedBox("value:IAM", "IAM", "", 1), new TypedBox("value:Boost", "Boost", "", 1)], total.Boxes);
        Assert.Equal([16, 26], Totals(rom, total));
    }

    [Fact]
    public void ATypedAxisWithNoNameThatFollowsALoggedValue_IsNamedByIt()
    {
        FloatRomBuilder builder = WithBase();
        builder.Table("Comp", 2, 1, [1, 0], builder.Axis("", "P99", "C", 0, 90));
        RomImage rom = builder.Build();

        Assert.Equal("P99", Make(rom, Recipe("Base", Part("Comp", PartWay.Add))).Boxes.Single().Name);
    }

    [Fact]
    public void ATypedAxisWithFixedLabelsThatAreNumbers_CanBeTypedIn()
    {
        FloatRomBuilder builder = WithBase();
        builder.Table("Comp", 2, 1, [1, 0], builder.Labels("Gear", null, "", "1", "2"));
        RomImage rom = builder.Build();

        CombinedTable total = Make(rom, Recipe("Base", Part("Comp", PartWay.Add)));

        Assert.Equal(2, total.Boxes.Single().Start);
        Assert.Equal([11, 21], Totals(rom, total, new() { ["axis:name:Gear:"] = 1 }));
    }

    [Fact]
    public void ATypedAxisWithLabelsThatArentNumbers_CantBeWorkedOut()
    {
        FloatRomBuilder builder = WithBase();
        builder.Table("Comp", 2, 1, [1, 0], builder.Labels("Mode", null, "", "Low", "High"));
        RomImage rom = builder.Build();

        CombinedTableFinder.FindAll(rom, [Recipe("Base", Part("Comp", PartWay.Add))], out List<UnavailableCombinedTable> unavailable);

        Assert.Equal("Comp's Mode axis has labels that aren't numbers, so it can't be lined up or typed in.", Assert.Single(unavailable).Reason);
    }

    // A coolant axis stored as floats, as on many ECUs. 20.1 isn't a float exactly: it's kept as
    // 20.100000381469727. The part does least at 20.1, so the box starts there.
    private static (RomImage Rom, CombinedTable Combined) WithFloatCoolantAxis()
    {
        FloatRomBuilder builder = WithBase();
        builder.Table("Comp", 3, 1, [0, 1, 2], builder.Axis("Coolant", null, "C", 20.1, 50, 90));
        RomImage rom = builder.Build();
        return (rom, Make(rom, Recipe("Base", Part("Comp", PartWay.Add))));
    }

    [Fact]
    public void ABoxStartingAtAFloatLabel_IsSentAsTheLabelReads_NotWithTheFloatsLeftovers()
    {
        // The page puts the value in the box as it comes, so 20.100000381469727 would show
        // there, while the "Shown at" line says 20.1.
        (RomImage rom, CombinedTable combined) = WithFloatCoolantAxis();

        TypedValueInfo box = Assert.Single(CombinedTableText.TypedValues(combined, NothingTyped, EcuKind.ThirtyTwoBit));

        Assert.Equal("Shown at Coolant 20.1 C.", CombinedTableText.ShownAt(rom, combined, [box]));
        Assert.Equal(20.1, box.Value);
    }

    [Fact]
    public void TypingTheLowestLabelAsItReads_IsntPastTheEndOfTheAxis()
    {
        // The status would say "past the end of Comp's Coolant axis (20.1 to 90)" for 20.1.
        (RomImage rom, CombinedTable combined) = WithFloatCoolantAxis();

        Assert.Empty(combined.AxesPastTheirEnds(rom, "axis:name:Coolant:C", 20.1));
    }

    [Fact]
    public void ABoxForAnAxisWithAFloatLabel_StillReadsThePartAtThatLabel()
    {
        (RomImage rom, CombinedTable combined) = WithFloatCoolantAxis();

        Assert.Equal([10, 20], Totals(rom, combined));
        Assert.Equal([10, 20], Totals(rom, combined, new() { ["axis:name:Coolant:C"] = 20.1 }));
        Assert.Equal([11, 21], Totals(rom, combined, new() { ["axis:name:Coolant:C"] = 50 }));
    }

    // An axis of 0 and 0.4 that shows whole numbers, so both labels read as 0. The part adds 4
    // at 0 and nothing at 0.4.
    private static (RomImage Rom, CombinedTable Combined) WithAxisShownCoarserThanItsLabels()
    {
        FloatRomBuilder builder = WithBase();
        builder.Table("Comp", 2, 1, [4, 0], builder.AxisShownAs("Boost", "bar", "0", 0, 0.4));
        RomImage rom = builder.Build();
        return (rom, Make(rom, Recipe("Base", Part("Comp", PartWay.Add))));
    }

    [Fact]
    public void ABoxOnAnAxisShownCoarserThanItsLabels_StillStartsWhereThePartDoesLeast()
    {
        // Rounding the start to the axis's format must not move it to another label: here 0.4
        // would read as 0, where the part adds the most.
        (RomImage rom, CombinedTable combined) = WithAxisShownCoarserThanItsLabels();

        Assert.Equal([10, 20], Totals(rom, combined));
    }

    [Fact]
    public void TypingTheHighestLabel_OfAnAxisShownCoarserThanItsLabels_IsntPastTheEnd()
    {
        (RomImage rom, CombinedTable combined) = WithAxisShownCoarserThanItsLabels();

        Assert.Empty(combined.AxesPastTheirEnds(rom, "axis:name:Boost:bar", 0.4));
    }

    [Fact]
    public void AWholeNumberAxisScaledByATenth_IsTypedInAsItsLabelsRead()
    {
        // An axis stored as whole numbers 1, 2 and 3, times 0.1. In a double 3 * 0.1 is
        // 0.30000000000000004, while the grid shows 0.3. The part adds 4, 2 and 0 along it, so
        // the box starts at the last label, where typing 0.3 would be past the end if the
        // labels weren't rounded the way they read.
        var scaledByATenth = new Scaling("bar", "x*0.1", "x/0.1", "0.0", 0.1, 1);
        var stored = new StoredValues(4000, 3, StorageType.Parse("uint8", "big"), scaledByATenth);
        FloatRomBuilder builder = WithBase();
        builder.Table("Comp", 3, 1, [4, 2, 0], new Axis("Boost", null, "bar", stored, Labels: null));
        RomImage built = builder.Build();
        byte[] bytes = built.ReadBytes(0, 4096);
        bytes[4000] = 1;
        bytes[4001] = 2;
        bytes[4002] = 3;
        var rom = new ThirtyTwoBitRom("parts.bin", bytes, built.Tables);
        CombinedTable combined = Make(rom, Recipe("Base", Part("Comp", PartWay.Add)));

        // Make sure the label really has the leftovers, or this test would show nothing.
        Assert.NotEqual(0.3, rom.ReadValue(stored, 2));

        Assert.Equal(0.3, combined.Boxes.Single().Start);
        TypedValueInfo box = Assert.Single(CombinedTableText.TypedValues(combined, NothingTyped, EcuKind.ThirtyTwoBit));
        Assert.Equal(0.3, box.Value);
        Assert.Equal("Shown at Boost 0.3 bar.", CombinedTableText.ShownAt(rom, combined, [box]));
        Assert.Empty(combined.AxesPastTheirEnds(rom, "axis:name:Boost:bar", 0.3));
        // Typed as it reads, it lands exactly on the last label, where the part adds nothing.
        Assert.Equal([10, 20], Totals(rom, combined, new() { ["axis:name:Boost:bar"] = 0.3 }));
        Assert.Equal([12, 22], Totals(rom, combined, new() { ["axis:name:Boost:bar"] = 0.2 }));
    }

    [Fact]
    public void AnAxisOfOneTableTypedInTwice_InTwoOfItsAxes_SharesOneBox()
    {
        // Both of the part's axes go by none of the base's, and follow the same thing.
        FloatRomBuilder builder = WithBase();
        builder.Table("Comp", 2, 2, [0, 1, 2, 3],
            builder.Axis("Coolant", "P99", "C", 0, 90),
            builder.Axis("Water", "P99", "C", 0, 90));
        RomImage rom = builder.Build();

        CombinedTable combined = Make(rom, Recipe("Base", Part("Comp", PartWay.Add)));

        Assert.Equal(["axis:log:P99:C"], combined.Boxes.Select(box => box.Key));
        Assert.Equal([13, 23], Totals(rom, combined, new() { ["axis:log:P99:C"] = 90 }));
    }

    // The line above the grid, for a base with these parts added, with nothing typed.
    private static string? ShownAt(FloatRomBuilder builder, params string[] parts)
    {
        RomImage rom = builder.Build();
        CombinedTable combined = Make(rom, Recipe("Base", [.. parts.Select(name => Part(name, PartWay.Add))]));
        return CombinedTableText.ShownAt(rom, combined, CombinedTableText.TypedValues(combined, NothingTyped, rom.EcuKind));
    }

    [Theory]
    [InlineData(new double[] { 0, 0, 0 }, " Comp is 0.00 at every Coolant, so changing that makes no difference to it.")]
    [InlineData(new double[] { 2.5, 2.5, 2.5 }, " Comp is 2.50 at every Coolant, so changing that makes no difference to it.")]
    [InlineData(new double[] { 0, 0, 1 }, "")]
    [InlineData(new double[] { 0, 0.001, 0 }, "")] // all shown as 0.00, but they do differ
    public void ShownAt_SaysWhenAPartIsTheSameAllAlongItsTypedAxis(double[] cells, string sentence)
    {
        FloatRomBuilder across = WithBase();
        across.Table("Comp", 3, 1, cells, across.Axis("Coolant", null, "C", 90, 40, 0));
        FloatRomBuilder down = WithBase();
        down.Table("Comp", 1, 3, cells, null, down.Axis("Coolant", null, "C", 90, 40, 0));

        Assert.Equal("Shown at Coolant 90 C." + sentence, ShownAt(across, "Comp"));
        Assert.Equal("Shown at Coolant 90 C." + sentence, ShownAt(down, "Comp"));
    }

    [Theory]
    [InlineData(new double[] { 1, 1, 2, 2 }, " Comp is the same at every Coolant, so changing that makes no difference to it.")]
    [InlineData(new double[] { 1, 2, 1, 2 }, "")] // varies along coolant, not along load
    public void ShownAt_WithOneAxisTyped_LooksAlongThatOneOnly(double[] cells, string sentence)
    {
        // Coolant across, load (matched with the base) down.
        FloatRomBuilder builder = WithBase();
        builder.Table("Comp", 2, 2, cells,
            builder.Axis("Coolant", null, "C", 90, 0),
            builder.Axis("Engine Load", "P1", "g/rev", 0.5, 1.5));

        Assert.Equal("Shown at Coolant 90 C." + sentence, ShownAt(builder, "Comp"));
    }

    [Theory]
    [InlineData(new double[] { 3, 3, 3, 3 }, " Comp is 3.00 at every Coolant and Gear, so changing those makes no difference to it.")]
    [InlineData(new double[] { 1, 1, 2, 2 }, " Comp is the same at every Coolant, so changing that makes no difference to it.")]
    [InlineData(new double[] { 1, 2, 1, 2 }, " Comp is the same at every Gear, so changing that makes no difference to it.")]
    [InlineData(new double[] { 1, 2, 3, 4 }, "")]
    public void ShownAt_WithTwoAxesTyped_NamesTheOnesThatMakeNoDifference(double[] cells, string sentence)
    {
        FloatRomBuilder builder = WithBase();
        builder.Table("Comp", 2, 2, cells,
            builder.Axis("Coolant", null, "C", 90, 0),
            builder.Axis("Gear", null, "", 2, 1));

        // Whichever cells they start at, the sentences come after the first full stop.
        string shownAt = ShownAt(builder, "Comp")!;
        Assert.StartsWith("Shown at Coolant ", shownAt);
        Assert.Equal(sentence, shownAt[(shownAt.IndexOf('.') + 1)..]);
    }

    [Theory]
    [InlineData(new double[] { 3, 3, 3, 3 }, " Comp is 3.00 at every Coolant, so changing that makes no difference to it.")]
    [InlineData(new double[] { 1, 1, 2, 2 }, "")] // typing moves down too, where it varies
    [InlineData(new double[] { 1, 2, 1, 2 }, "")]
    public void ShownAt_WithOneBoxForBothAxes_SpeaksOnlyWhenEveryCellIsTheSame(double[] cells, string sentence)
    {
        FloatRomBuilder builder = WithBase();
        builder.Table("Comp", 2, 2, cells,
            builder.Axis("Coolant", "P99", "C", 90, 0),
            builder.Axis("Water", "P99", "C", 90, 0));

        string shownAt = ShownAt(builder, "Comp")!;
        Assert.StartsWith("Shown at Coolant ", shownAt);
        Assert.Equal(sentence, shownAt[(shownAt.IndexOf('.') + 1)..]);
    }

    [Fact]
    public void ShownAt_HasASentenceForEachFlatPart_InOrder_AndNoneForAPartWithNoTypedAxis()
    {
        FloatRomBuilder builder = WithBase();
        builder.Table("No Axis", 0);
        builder.Table("Load Comp", 2, 1, [0, 0], builder.Axis("Engine Load", "P1", "g/rev", 0.5, 1.5));
        builder.Table("By Gear", 2, 1, [1, 1], builder.Axis("Gear", null, "", 1, 2));
        builder.Table("By Coolant", 2, 1, [0, 0], builder.Axis("Coolant", null, "C", 0, 90));

        Assert.Equal("Shown at Gear 2 and Coolant 90 C."
            + " By Gear is 1.00 at every Gear, so changing that makes no difference to it."
            + " By Coolant is 0.00 at every Coolant, so changing that makes no difference to it.",
            ShownAt(builder, "No Axis", "Load Comp", "By Gear", "By Coolant"));
    }

    [Theory]
    [InlineData(0.1234, "0.1234")]
    [InlineData(0.12345, "0.1235")]
    [InlineData(16, "16")]
    [InlineData(-0.00001, "0")]
    public void TypedNumbers_AreShownWithUpToFourDecimals(double value, string text)
    {
        Assert.Equal(text, TypedValueText.Number(value));
    }
}
