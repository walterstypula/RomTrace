using System.Buffers.Binary;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Combined tables made of several parts, each put together with the base in its own way, on
/// made-up ROMs of float tables.
/// </summary>
public sealed class CombinedPartsTests
{
    private static readonly Dictionary<string, double> NothingTyped = new();

    private static TableStack Recipe(string baseTable, params TablePart[] parts) => new("Total", [baseTable], [.. parts]);

    private static TablePart Part(string table, PartWay way, string? times = null) => new([table], way, times);

    // The one combined table the recipe makes, failing with the reason if it isn't made.
    private static CombinedTable Make(RomImage rom, TableStack recipe)
    {
        List<CombinedTable> found = CombinedTable.FindAll(rom, [recipe], out List<string> leftOut);
        Assert.Empty(leftOut);
        return Assert.Single(found);
    }

    // Why the recipe was left out.
    private static string WhyLeftOut(RomImage rom, TableStack recipe)
    {
        Assert.Empty(CombinedTable.FindAll(rom, [recipe], out List<string> leftOut));
        return Assert.Single(leftOut);
    }

    private static List<double> Totals(RomImage rom, CombinedTable table, Dictionary<string, double>? typed = null) =>
        table.Totals(rom, table.ShownAs(rom, typed ?? NothingTyped));

    // A ROM of tables of one value each: a base of 12, and parts to put together with it.
    private static RomImage OneValueTables()
    {
        var rom = new FloatRomBuilder();
        rom.Table("Base", 12);
        rom.Table("Advance", 4);
        rom.Table("Plus 4", 4);
        rom.Table("Minus 1", -1);
        rom.Table("Times 1.5", 1.5);
        rom.Table("Times 0", 0);
        rom.Table("Times Minus 2", -2);
        return rom.Build();
    }

    [Fact]
    public void Add_AddsThePartsValue()
    {
        RomImage rom = OneValueTables();

        Assert.Equal([16], Totals(rom, Make(rom, Recipe("Base", Part("Advance", PartWay.Add)))));
    }

    [Fact]
    public void AddTimes_AddsThePartsValue_TimesTheTypedValue()
    {
        RomImage rom = OneValueTables();
        CombinedTable total = Make(rom, Recipe("Base", Part("Advance", PartWay.AddTimes, "IAM")));

        Assert.Equal([14], Totals(rom, total, new() { [CombinedTable.IamKey] = 0.5 }));
    }

    [Fact]
    public void Percent_MultipliesByOnePlusTheValueOverAHundred()
    {
        RomImage rom = OneValueTables();

        Assert.Equal(12.48, Totals(rom, Make(rom, Recipe("Base", Part("Plus 4", PartWay.Percent))))[0], 10);
    }

    [Fact]
    public void Multiply_MultipliesByThePartsValue()
    {
        RomImage rom = OneValueTables();

        Assert.Equal([18], Totals(rom, Make(rom, Recipe("Base", Part("Times 1.5", PartWay.Multiply)))));
    }

    [Fact]
    public void Parts_AreAppliedInTheOrderListed_LeftToRight()
    {
        // ((12 + 4) × 1.04) × 0.99 = 16.47, which is 12 × 1.0296 + 4.1184.
        RomImage rom = OneValueTables();
        CombinedTable total = Make(rom, Recipe("Base",
            Part("Advance", PartWay.AddTimes, "IAM"),
            Part("Plus 4", PartWay.Percent),
            Part("Minus 1", PartWay.Percent)));

        FactorAndAdded shown = total.ShownAs(rom, NothingTyped).Single();
        Assert.Equal(1.0296, shown.Factor, 10);
        Assert.Equal(4.1184, shown.Added, 10);
        Assert.Equal(16.4736, Totals(rom, total)[0], 10);
        Assert.Equal("Base + Advance × IAM × (1 + Plus 4 %) × (1 + Minus 1 %), worked out from left to right. Changing a value changes Base.", total.Description);
    }

    [Fact]
    public void AddingThenMultiplying_IsntTheSameAsMultiplyingThenAdding()
    {
        RomImage rom = OneValueTables();

        Assert.Equal([24], Totals(rom, Make(rom, Recipe("Base", Part("Advance", PartWay.Add), Part("Times 1.5", PartWay.Multiply)))));
        Assert.Equal([22], Totals(rom, Make(rom, Recipe("Base", Part("Times 1.5", PartWay.Multiply), Part("Advance", PartWay.Add)))));
    }

    [Fact]
    public void ARecipeNamedLikeATableInOtherCapitals_IsLeftOut()
    {
        RomImage rom = OneValueTables();
        var recipe = new TableStack("ADVANCE", ["Base"], [Part("Plus 4", PartWay.Add)]);

        Assert.Equal("ADVANCE: The ROM has a table of its own called ADVANCE.", WhyLeftOut(rom, recipe));
    }

    // A base of 3 loads by 2 speeds, with speed following logged value P2 and load P1:
    // 10, 20, 30 at 1000 rpm and 40, 50, 60 at 2000 rpm.
    private static FloatRomBuilder WithBase(out Axis speed, out Axis load)
    {
        var rom = new FloatRomBuilder();
        load = rom.Axis("Engine Load", "P1", "g/rev", 0.5, 1.0, 1.5);
        speed = rom.Axis("Engine Speed", "P2", "rpm", 1000, 2000);
        rom.Table("Base", 3, 2, [10, 20, 30, 40, 50, 60], load, speed);
        return rom;
    }

    [Fact]
    public void AnAxisFollowingTheSameLoggedValue_IsLinedUpWithIt_WhateverItsName()
    {
        // 1 at 1000 rpm and 3 at 2000 rpm, across the top.
        FloatRomBuilder builder = WithBase(out _, out _);
        builder.Table("By Revs", 2, 1, [1, 3], builder.Axis("Revs", "P2", "rpm", 1000, 2000));
        RomImage rom = builder.Build();

        Assert.Equal([11, 21, 31, 43, 53, 63], Totals(rom, Make(rom, Recipe("Base", Part("By Revs", PartWay.Add)))));
    }

    [Fact]
    public void AnAxisFollowingAnotherLoggedValue_IsntLinedUp_EvenWithTheSameName()
    {
        FloatRomBuilder builder = WithBase(out _, out _);
        builder.Table("Other Speed", 2, 1, [1, 3], builder.Axis("Engine Speed", "P99", "rpm", 1000, 2000));
        RomImage rom = builder.Build();

        Assert.Equal("Total: Other Speed's Engine Speed axis goes by none of Base's axes, so it needs a value typed in, which can't be done yet.",
            WhyLeftOut(rom, Recipe("Base", Part("Other Speed", PartWay.Add))));
    }

    [Fact]
    public void AnAxisFollowingNoLoggedValue_IsLinedUpByName_IgnoringCapitals()
    {
        // 1 at load 0.5 and 2 at load 1.5, so 1.5 at load 1.0.
        FloatRomBuilder builder = WithBase(out _, out _);
        builder.Table("By Load", 2, 1, [1, 2], builder.Axis("engine LOAD", null, "g/rev", 0.5, 1.5));
        RomImage rom = builder.Build();

        Assert.Equal([11, 21.5, 32, 41, 51.5, 62], Totals(rom, Make(rom, Recipe("Base", Part("By Load", PartWay.Add)))));
    }

    [Fact]
    public void AnAxisWithNumbersForFixedLabels_IsLinedUpToo()
    {
        FloatRomBuilder builder = WithBase(out _, out _);
        builder.Table("By Speed Labels", 2, 1, [1, 3], builder.Labels("Engine Speed", null, "rpm", "1000", "2000"));
        RomImage rom = builder.Build();

        Assert.Equal([11, 21, 31, 43, 53, 63], Totals(rom, Make(rom, Recipe("Base", Part("By Speed Labels", PartWay.Add)))));
    }

    [Fact]
    public void BothOfAPartsAxesGoingByOneBaseAxis_IsLeftOut()
    {
        FloatRomBuilder builder = WithBase(out _, out _);
        Axis revs = builder.Axis("Revs", "P2", "rpm", 1000, 2000);
        Axis rpm = builder.Axis("Rpm", "P2", "rpm", 1000, 2000);
        builder.Table("Speed By Speed", 2, 2, [1, 2, 3, 4], revs, rpm);
        RomImage rom = builder.Build();

        Assert.Equal("Total: Speed By Speed's Revs and Rpm axes both go by Base's Engine Speed axis.",
            WhyLeftOut(rom, Recipe("Base", Part("Speed By Speed", PartWay.Add))));
    }

    [Theory]
    [InlineData("F", "Degrees F")]
    [InlineData("Degrees F", "F")]
    [InlineData("degrees f", "DEGREES F")]
    public void Units_AreComparedBothWaysRound(string baseUnits, string partUnits)
    {
        var builder = new FloatRomBuilder();
        builder.Table("Base", 2, 1, [10, 20], builder.Axis("Coolant", null, baseUnits, 100, 200));
        builder.Table("Comp", 2, 1, [1, 2], builder.Axis("Coolant", null, partUnits, 100, 200));
        RomImage rom = builder.Build();

        Assert.Equal([11, 22], Totals(rom, Make(rom, Recipe("Base", Part("Comp", PartWay.Add)))));
    }

    [Fact]
    public void UnitsThatDiffer_AreLeftOut()
    {
        var builder = new FloatRomBuilder();
        builder.Table("Fuel Base", 2, 1, [10, 20], builder.Axis("Coolant", null, "C", 20, 90));
        builder.Table("Fuel Temp Comp", 2, 1, [1, 2], builder.Axis("Coolant", null, "F", 68, 194));
        RomImage rom = builder.Build();

        Assert.Equal("Total: Fuel Temp Comp's Coolant axis is in F, but Fuel Base's is in C.",
            WhyLeftOut(rom, Recipe("Fuel Base", Part("Fuel Temp Comp", PartWay.Percent))));
    }

    [Fact]
    public void TwoAxesWithNoUnits_Match()
    {
        var builder = new FloatRomBuilder();
        builder.Table("Base", 2, 1, [10, 20], builder.Axis("Step", null, "", 1, 2));
        builder.Table("Comp", 2, 1, [1, 2], builder.Axis("Step", null, " ", 1, 2));
        RomImage rom = builder.Build();

        Assert.Equal([11, 22], Totals(rom, Make(rom, Recipe("Base", Part("Comp", PartWay.Add)))));
    }

    [Fact]
    public void OneAxisWithNoUnits_MatchesWhenBothFollowTheSameLoggedValue()
    {
        var builder = new FloatRomBuilder();
        builder.Table("Base", 2, 1, [10, 20], builder.Axis("Coolant", "P99", "C", 20, 90));
        builder.Table("Comp", 2, 1, [1, 2], builder.Axis("Coolant Temp", "P99", "", 20, 90));
        RomImage rom = builder.Build();

        Assert.Equal([11, 22], Totals(rom, Make(rom, Recipe("Base", Part("Comp", PartWay.Add)))));
    }

    [Fact]
    public void APartsAxisWithNoUnits_MatchedOnlyByName_IsLeftOut()
    {
        var builder = new FloatRomBuilder();
        builder.Table("Base", 2, 1, [10, 20], builder.Axis("Coolant", "P99", "C", 20, 90));
        builder.Table("Comp", 2, 1, [1, 2], builder.Axis("Coolant", null, "", 20, 90));
        RomImage rom = builder.Build();

        Assert.Equal("Total: Comp's Coolant axis gives no units, so it can't be checked against Base's.",
            WhyLeftOut(rom, Recipe("Base", Part("Comp", PartWay.Add))));
    }

    [Fact]
    public void ABaseAxisWithNoUnits_MatchedOnlyByName_IsLeftOut()
    {
        var builder = new FloatRomBuilder();
        builder.Table("Base", 2, 1, [10, 20], builder.Axis("Coolant", null, "", 20, 90));
        builder.Table("Comp", 2, 1, [1, 2], builder.Axis("Coolant", "P99", "C", 20, 90));
        RomImage rom = builder.Build();

        Assert.Equal("Total: Base's Coolant axis gives no units, so it can't be checked against Comp's.",
            WhyLeftOut(rom, Recipe("Base", Part("Comp", PartWay.Add))));
    }

    [Fact]
    public void ABaseAxisWithLabelsThatArentNumbers_IsLeftOut()
    {
        var builder = new FloatRomBuilder();
        builder.Table("Base", 2, 1, [10, 20], builder.Labels("Mode", null, "", "Low", "High"));
        builder.Table("Comp", 2, 1, [1, 2], builder.Axis("Mode", null, "", 1, 2));
        RomImage rom = builder.Build();

        Assert.Equal("Total: Base's Mode axis has labels that aren't numbers, so it can't be lined up or typed in.",
            WhyLeftOut(rom, Recipe("Base", Part("Comp", PartWay.Add))));
    }

    [Fact]
    public void AnAxisThatFollowsNothingAndHasNoName_IsLeftOut()
    {
        FloatRomBuilder builder = WithBase(out _, out _);
        builder.Table("Nameless", 2, 1, [1, 2], builder.Axis("", null, "rpm", 1000, 2000));
        RomImage rom = builder.Build();

        Assert.Equal("Total: Nameless's axis doesn't say what it follows, so it can't be lined up or typed in.",
            WhyLeftOut(rom, Recipe("Base", Part("Nameless", PartWay.Add))));
    }

    [Fact]
    public void AnAxisFollowingTheSameLoggedValue_InOtherUnits_IsLeftOut_NotTypedIn()
    {
        // The same logged value in other units is the same thing, so a typed box would hide that.
        var builder = new FloatRomBuilder();
        builder.Table("Base", 2, 1, [10, 20], builder.Axis("Coolant", "P99", "C", 20, 90));
        builder.Table("Comp", 2, 1, [1, 2], builder.Axis("Coolant Temp", "P99", "F", 68, 194));
        RomImage rom = builder.Build();

        Assert.Equal("Total: Comp's Coolant Temp axis is in F, but Base's is in C.",
            WhyLeftOut(rom, Recipe("Base", Part("Comp", PartWay.Add))));
    }

    [Fact]
    public void PastEitherEndOfAPartsAxis_TheEndsValueIsUsed()
    {
        // The part goes from 1 at 1000 rpm to 3 at 3000 rpm; the base starts below it and ends
        // above it.
        var builder = new FloatRomBuilder();
        builder.Table("Base", 3, 1, [10, 20, 30], builder.Axis("Engine Speed", "P2", "rpm", 500, 2000, 4000));
        builder.Table("Comp", 2, 1, [1, 3], builder.Axis("Revs", "P2", "rpm", 1000, 3000));
        RomImage rom = builder.Build();

        Assert.Equal([11, 22, 33], Totals(rom, Make(rom, Recipe("Base", Part("Comp", PartWay.Add)))));
    }

    [Fact]
    public void PastTheEnds_OfBothAxesOfATwoAxisPart_TheCornersValueIsUsed()
    {
        // The part covers loads 0.75 to 1.25 and 1200 to 1800 rpm only, so every base cell is
        // past an end of one axis or both.
        FloatRomBuilder builder = WithBase(out _, out _);
        builder.Table("Small Comp", 2, 2, [1, 2, 3, 4],
            builder.Axis("Engine Load", "P1", "g/rev", 0.75, 1.25),
            builder.Axis("Engine Speed", "P2", "rpm", 1200, 1800));
        RomImage rom = builder.Build();

        // Load 1.0 is half way along, so 1.5 at the low speed and 3.5 at the high one.
        Assert.Equal([11, 21.5, 32, 43, 53.5, 64], Totals(rom, Make(rom, Recipe("Base", Part("Small Comp", PartWay.Add)))));
    }

    [Fact]
    public void APartWithItsAxesTheOtherWayRound_IsLinedUpByWhatEachFollows()
    {
        // The base has load across and speed down; this part has speed across and load down.
        // Its cells, row by row (a row for each load): 1, 2 at 0.5; 3, 4 at 1.0; 5, 6 at 1.5.
        FloatRomBuilder builder = WithBase(out _, out _);
        builder.Table("Swapped", 2, 3, [1, 2, 3, 4, 5, 6],
            builder.Axis("Revs", "P2", "rpm", 1000, 2000),
            builder.Axis("Load", "P1", "g/rev", 0.5, 1.0, 1.5));
        RomImage rom = builder.Build();

        CombinedTable total = Make(rom, Recipe("Base", Part("Swapped", PartWay.Multiply)));

        // At 1000 rpm the loads give 1, 3, 5; at 2000 rpm 2, 4, 6.
        Assert.Equal([10, 60, 150, 80, 200, 360], Totals(rom, total));
        Assert.Equal("Engine Speed", total.Parts.Single().AcrossGoesBy!.Name);
        Assert.Equal("Engine Load", total.Parts.Single().DownGoesBy!.Name);
    }

    // A base of 12, with 4 added, then 25% more, then all of it doubled: (12 + 4) × 1.25 × 2 = 40,
    // which is 12 × 2.5 + 10.
    private static RomImage AddPercentMultiplyTables()
    {
        var rom = new FloatRomBuilder();
        rom.Table("Base", 12);
        rom.Table("Plus 4", 4);
        rom.Table("Plus 25", 25);
        rom.Table("Times 2", 2);
        rom.Table("Minus 100", -100);
        return rom.Build();
    }

    private static TableStack AddPercentMultiply() =>
        Recipe("Base", Part("Plus 4", PartWay.Add), Part("Plus 25", PartWay.Percent), Part("Times 2", PartWay.Multiply));

    [Fact]
    public void TypingATotal_ThroughPercentAndMultiplyParts_SetsTheBaseSoTheTotalReadsBackAsTyped()
    {
        RomImage rom = AddPercentMultiplyTables();
        CombinedTable total = Make(rom, AddPercentMultiply());
        Assert.Equal([40], Totals(rom, total));

        // (50 - 10) ÷ 2.5 = 16.
        EditResult result = ValueEditor.Set(rom, total.Base.Cells!, [0], 50, total.ShownAs(rom, NothingTyped));

        Assert.Equal(new EditResult(Changed: 1), result);
        Assert.Equal(16, rom.ReadValue(total.Base.Cells!, 0));
        Assert.Equal([50], Totals(rom, total));
        // Only the base changes.
        Assert.Equal(4, rom.ReadValue(rom.FindTable("Plus 4")!.Cells!, 0));
        Assert.Equal(25, rom.ReadValue(rom.FindTable("Plus 25")!.Cells!, 0));
        Assert.Equal(2, rom.ReadValue(rom.FindTable("Times 2")!.Cells!, 0));
    }

    [Fact]
    public void UndoingATotalTypedThroughParts_PutsTheBaseBackExactly_InOneStep()
    {
        RomImage rom = AddPercentMultiplyTables();
        CombinedTable total = Make(rom, AddPercentMultiply());

        ValueEditor.Set(rom, total.Base.Cells!, [0], 43.21, total.ShownAs(rom, NothingTyped));
        Assert.NotEqual(12, rom.ReadValue(total.Base.Cells!, 0));

        rom.Undo();

        Assert.False(rom.CanUndo);
        Assert.Equal(12, rom.ReadValue(total.Base.Cells!, 0));
        Assert.Equal([40], Totals(rom, total));
        Assert.False(rom.HasUnsavedChanges);
    }

    [Fact]
    public void APercentOfMinus100_MultipliesByNothing_SoTypingThereIsLeftAndCounted()
    {
        RomImage rom = AddPercentMultiplyTables();
        CombinedTable total = Make(rom, Recipe("Base", Part("Plus 4", PartWay.Add), Part("Minus 100", PartWay.Percent)));
        Assert.Equal([0], Totals(rom, total));

        EditResult result = ValueEditor.Set(rom, total.Base.Cells!, [0], 10, total.ShownAs(rom, NothingTyped));

        Assert.Equal(new EditResult(Changed: 0, Unreachable: 1), result);
        Assert.Equal(12, rom.ReadValue(total.Base.Cells!, 0));
        Assert.False(rom.CanUndo);
    }

    [Theory]
    [InlineData("Times 0")]
    [InlineData("Times Minus 2")]
    public void TypingWhereAPartMultipliesBy0OrLess_IsLeftAndCounted(string part)
    {
        RomImage rom = OneValueTables();
        CombinedTable total = Make(rom, Recipe("Base", Part(part, PartWay.Multiply)));

        EditResult result = ValueEditor.Set(rom, total.Base.Cells!, [0], 10, total.ShownAs(rom, NothingTyped));

        Assert.Equal(new EditResult(Changed: 0, Unreachable: 1), result);
        Assert.Equal(12, rom.ReadValue(total.Base.Cells!, 0));
        Assert.False(rom.CanUndo);
    }

    [Theory]
    [InlineData(0.004, false)]
    [InlineData(0.0999, false)]
    [InlineData(0.1, true)]
    [InlineData(0.5, true)]
    public void OnAFloatBase_TypingWhereAPartMultipliesByLessThanATenth_IsLeftAndCounted(double factor, bool changed)
    {
        // Worked back through a tiny factor, 10 would need a base of 2500 or so, which the
        // combined table would hide.
        var builder = new FloatRomBuilder();
        builder.Table("Base", 12);
        builder.Table("Small", factor);
        RomImage rom = builder.Build();
        CombinedTable total = Make(rom, Recipe("Base", Part("Small", PartWay.Multiply)));

        EditResult result = ValueEditor.Set(rom, total.Base.Cells!, [0], 10, total.ShownAs(rom, NothingTyped));

        if (changed)
        {
            Assert.Equal(new EditResult(Changed: 1), result);
            Assert.Equal(10, Totals(rom, total)[0], 5);
        }
        else
        {
            Assert.Equal(new EditResult(Changed: 0, Unreachable: 1), result);
            Assert.Equal(12, rom.ReadValue(total.Base.Cells!, 0));
        }
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void TypingWhereAPartsValueIsntANumber_IsRefused_AndWritesNothing(double badValue)
    {
        // The first base cell's part is a number. The second's is worked out next to one that
        // isn't, so it isn't either, and the whole edit is refused.
        var builder = new FloatRomBuilder();
        Axis speed = builder.Axis("Engine Speed", "P2", "rpm", 1000, 2000);
        builder.Table("Base", 2, 1, [10, 20], speed);
        builder.Table("Comp", 3, 1, [1, 2, badValue], builder.Axis("Revs", "P2", "rpm", 1000, 2000, 3000));
        RomImage rom = builder.Build();
        CombinedTable total = Make(rom, Recipe("Base", Part("Comp", PartWay.Multiply)));

        var error = Assert.Throws<ArgumentException>(() =>
            ValueEditor.Set(rom, total.Base.Cells!, [0, 1], 5, total.ShownAs(rom, NothingTyped)));

        Assert.Equal("A part's value isn't a number there, so nothing was changed.", error.Message);
        Assert.False(rom.HasUnsavedChanges);
    }

    [Theory]
    [InlineData(-95, false)] // multiplies by 0.05
    [InlineData(-90.5, false)] // by 0.095
    [InlineData(-90, true)]  // by exactly 0.1, which is taken
    [InlineData(-50, true)]
    public void APercentPart_BelowATenth_IsLeftAndCounted_AndATenthIsTaken(double percent, bool changed)
    {
        // 10 through 1 + percent / 100. At -90% that's a tenth, so a base of 100.
        var builder = new FloatRomBuilder();
        builder.Table("Base", 12);
        builder.Table("Comp", percent);
        RomImage rom = builder.Build();
        CombinedTable total = Make(rom, Recipe("Base", Part("Comp", PartWay.Percent)));

        EditResult result = ValueEditor.Set(rom, total.Base.Cells!, [0], 10, total.ShownAs(rom, NothingTyped));

        if (changed)
        {
            Assert.Equal(new EditResult(Changed: 1), result);
            Assert.Equal(10, Totals(rom, total)[0], 5);
        }
        else
        {
            Assert.Equal(new EditResult(Changed: 0, Unreachable: 1), result);
            Assert.Equal(12, rom.ReadValue(total.Base.Cells!, 0));
        }
    }

    [Fact]
    public void ATenthAtOneCellAndLessAtAnother_ChangesOne_CountsTheOther_AsOneUndoStep()
    {
        // The part multiplies the first base cell by 0.1 and the second by 0.09.
        var builder = new FloatRomBuilder();
        Axis speed = builder.Axis("Engine Speed", "P2", "rpm", 1000, 2000);
        builder.Table("Base", 2, 1, [10, 20], speed);
        builder.Table("Factor", 2, 1, [0.1, 0.09], speed);
        RomImage rom = builder.Build();
        CombinedTable total = Make(rom, Recipe("Base", Part("Factor", PartWay.Multiply)));

        EditResult result = ValueEditor.Set(rom, total.Base.Cells!, [0, 1], 5, total.ShownAs(rom, NothingTyped));

        Assert.Equal(new EditResult(Changed: 1, Unreachable: 1), result);
        Assert.Equal(50, rom.ReadValue(total.Base.Cells!, 0), 4);
        Assert.Equal(20, rom.ReadValue(total.Base.Cells!, 1));

        rom.Undo();
        Assert.False(rom.CanUndo);
        Assert.False(rom.HasUnsavedChanges);
    }

    [Fact]
    public void APartWhoseCellsOverlapTheEndOfTheBasesAcrossAxis_IsLeftOut()
    {
        // A one-value table stored at the last of the base's loads, across the top.
        FloatRomBuilder builder = WithBase(out _, out Axis load);
        StoredValues loads = load.Values!;
        builder.Add(new TableDefinition
        {
            Name = "Last Load",
            Category = "Made Up",
            Kind = TableKind.Table2D,
            SizeX = 1,
            Cells = loads with { Address = loads.AddressOf(2), Count = 1 },
        });
        RomImage rom = builder.Build();

        Assert.Equal("Total: Last Load and Base share their place in the ROM, so they can't be combined.",
            WhyLeftOut(rom, Recipe("Base", Part("Last Load", PartWay.Add))));
    }

    [Fact]
    public void APartStoredRightAfterTheBasesCells_IsFine()
    {
        // Next to the base's cells, not on them: no byte in common.
        FloatRomBuilder builder = WithBase(out _, out _);
        StoredValues baseCells = builder.Get("Base").Cells!;
        builder.Add(new TableDefinition
        {
            Name = "Next Door",
            Category = "Made Up",
            Kind = TableKind.Table2D,
            SizeX = 1,
            Cells = baseCells with { Address = baseCells.End, Count = 1 },
        });
        RomImage rom = builder.Build();

        Assert.Single(CombinedTable.FindAll(rom, [Recipe("Base", Part("Next Door", PartWay.Add))], out List<string> leftOut));
        Assert.Empty(leftOut);
    }

    [Fact]
    public void APartStoredInTheBasesCells_UnderAnotherName_IsLeftOut()
    {
        var builder = new FloatRomBuilder();
        builder.Table("Base", 2, 1, [10, 20]);
        builder.Add(builder.Get("Base") with { Name = "Base Again" });
        RomImage rom = builder.Build();

        Assert.Equal("Total: Base Again and Base share their place in the ROM, so they can't be combined.",
            WhyLeftOut(rom, Recipe("Base", Part("Base Again", PartWay.Add))));
    }

    [Fact]
    public void APartWhoseCellsOverlapTheBasesCells_ByOneValue_IsLeftOut()
    {
        // A one-value table stored at the base's second value.
        var builder = new FloatRomBuilder();
        builder.Table("Base", 2, 1, [10, 20]);
        StoredValues baseCells = builder.Get("Base").Cells!;
        builder.Add(builder.Get("Base") with { Name = "Overlap", SizeX = 1, Cells = baseCells with { Address = baseCells.AddressOf(1), Count = 1 } });
        RomImage rom = builder.Build();

        Assert.Equal("Total: Overlap and Base share their place in the ROM, so they can't be combined.",
            WhyLeftOut(rom, Recipe("Base", Part("Overlap", PartWay.Add))));
    }

    [Fact]
    public void APartWhoseAxisIsStoredInTheBasesCells_IsLeftOut()
    {
        // Typing into the base would move the part's axis.
        FloatRomBuilder builder = WithBase(out _, out _);
        StoredValues baseCells = builder.Get("Base").Cells!;
        var axisInBase = new Axis("Revs", "P2", "rpm", baseCells with { Count = 2 }, Labels: null);
        builder.Table("Comp", 2, 1, [1, 2], axisInBase);
        RomImage rom = builder.Build();

        Assert.Equal("Total: Comp and Base share their place in the ROM, so they can't be combined.",
            WhyLeftOut(rom, Recipe("Base", Part("Comp", PartWay.Add))));
    }

    [Fact]
    public void APartWhoseCellsAreTheBasesAxis_IsLeftOut()
    {
        FloatRomBuilder builder = WithBase(out Axis speed, out _);
        builder.Add(new TableDefinition { Name = "Speeds", Category = "Made Up", Kind = TableKind.Table2D, SizeX = 2, Cells = speed.Values });
        RomImage rom = builder.Build();

        Assert.Equal("Total: Speeds and Base share their place in the ROM, so they can't be combined.",
            WhyLeftOut(rom, Recipe("Base", Part("Speeds", PartWay.Add))));
    }

    [Fact]
    public void TwoPartsStoredInTheSameBytes_AreLeftOut()
    {
        var builder = new FloatRomBuilder();
        builder.Table("Base", 12);
        builder.Table("Comp", 1);
        builder.Add(builder.Get("Comp") with { Name = "Comp Again" });
        RomImage rom = builder.Build();

        Assert.Equal("Total: Comp Again and Comp share their place in the ROM, so they can't be combined.",
            WhyLeftOut(rom, Recipe("Base", Part("Comp", PartWay.Add), Part("Comp Again", PartWay.Add))));
    }

    [Fact]
    public void APartSharingTheBasesAxis_IsFine()
    {
        // Many ROMs keep one axis for several tables.
        FloatRomBuilder builder = WithBase(out Axis speed, out _);
        builder.Table("Comp", 2, 1, [1, 3], speed);
        RomImage rom = builder.Build();

        Assert.Equal([11, 21, 31, 43, 53, 63], Totals(rom, Make(rom, Recipe("Base", Part("Comp", PartWay.Add)))));
    }

    [Fact]
    public void UsesIam_OnlyWhenAPartIsAddedTimesTheIam()
    {
        RomImage rom = OneValueTables();

        Assert.True(Make(rom, Recipe("Base", Part("Advance", PartWay.AddTimes, "iam"))).UsesIam);
        Assert.False(Make(rom, Recipe("Base", Part("Advance", PartWay.Add), Part("Plus 4", PartWay.Percent))).UsesIam);
    }

    [Fact]
    public void SameUnits_TakesUnitsWrittenEitherWayRound()
    {
        Assert.True(CombinedTable.SameUnits("Degrees F", "F"));
        Assert.True(CombinedTable.SameUnits("F", "Degrees F"));
        Assert.True(CombinedTable.SameUnits("RPM", "rpm"));
        Assert.False(CombinedTable.SameUnits("C", "F"));
    }

    /// <summary>
    /// Builds a made-up ROM of tables and axes stored as floats, each in its own place.
    /// </summary>
    private sealed class FloatRomBuilder
    {
        private static readonly StorageType Float = StorageType.Parse("float", "big");
        private readonly byte[] _bytes = new byte[4096];
        private readonly List<TableDefinition> _tables = [];
        private int _next;

        public Axis Axis(string name, string? logParam, string units, params double[] values) =>
            new(name, logParam, units, Floats(units, values), Labels: null);

        public Axis Labels(string name, string? logParam, string units, params string[] labels) =>
            new(name, logParam, units, Values: null, labels);

        // A table of one value, with no axes.
        public void Table(string name, double value) => Table(name, 1, 1, [value]);

        public void Table(string name, int sizeX, int sizeY, double[] cells, Axis? across = null, Axis? down = null)
        {
            _tables.Add(new TableDefinition
            {
                Name = name,
                Category = "Made Up",
                Kind = sizeY > 1 ? TableKind.Table3D : TableKind.Table2D,
                SizeX = sizeX,
                SizeY = sizeY,
                Cells = Floats("degrees", cells),
                XAxis = across,
                YAxis = down,
            });
        }

        // A table added so far, to make another from it, such as one stored in the same bytes.
        public TableDefinition Get(string name) => _tables.Single(t => t.Name == name);

        // Adds a table made elsewhere, stored wherever it says.
        public void Add(TableDefinition table) => _tables.Add(table);

        public RomImage Build() => new("parts.bin", _bytes, _tables);

        private StoredValues Floats(string units, double[] values)
        {
            var stored = new StoredValues(_next, values.Length, Float, new Scaling(units, "x", "x", "0.00", 0.01, 0.1));
            for (int i = 0; i < values.Length; i++)
            {
                BinaryPrimitives.WriteSingleBigEndian(_bytes.AsSpan(stored.AddressOf(i)), (float)values[i]);
            }
            _next = stored.End;
            return stored;
        }
    }
}
