namespace RomTrace.RomEditor.Tests;

public sealed class ValueEditorTests : IDisposable
{
    private readonly TestRom _testRom = new();
    private readonly RomImage _rom;
    private readonly TableDefinition _timing;   // 3 x 2, 0 to 25 degrees in steps of 5, stored at 0.5 degree a step

    public ValueEditorTests()
    {
        _rom = _testRom.Open();
        _timing = _rom.FindTable("Sample Timing")!;
    }

    public void Dispose() => _testRom.Dispose();

    private List<double> Values(StoredValues values) =>
        Enumerable.Range(0, values.Count).Select(i => _rom.ReadValue(values, i)).ToList();

    [Fact]
    public void Set_ChangesTheChosenCells_ToTheNearestValueTheRomCanStore()
    {
        EditResult result = ValueEditor.Set(_rom, _timing.Cells!, [0, 4], 12.3);

        Assert.Equal(new EditResult(Changed: 2), result);
        Assert.Equal([12.5, 5, 10, 15, 12.5, 25], Values(_timing.Cells!));
    }

    [Fact]
    public void Add_And_MultiplyBy_WorkFromEachCellsOwnValue()
    {
        ValueEditor.Add(_rom, _timing.Cells!, [1, 2], 1.5);
        Assert.Equal([0, 6.5, 11.5, 15, 20, 25], Values(_timing.Cells!));

        ValueEditor.MultiplyBy(_rom, _timing.Cells!, [4, 5], 1.1);
        Assert.Equal([0, 6.5, 11.5, 15, 22, 27.5], Values(_timing.Cells!));
    }

    [Fact]
    public void MultiplyBy_1Point1_MakesValues10PercentBigger_And0Point9_10PercentSmaller()
    {
        ValueEditor.MultiplyBy(_rom, _timing.Cells!, [4], 1.1);
        ValueEditor.MultiplyBy(_rom, _timing.Cells!, [5], 0.9);

        // 20 × 1.1 and 25 × 0.9; 22.5 is one the ROM can store, in steps of 0.5.
        Assert.Equal([0, 5, 10, 15, 22, 22.5], Values(_timing.Cells!));
    }

    [Fact]
    public void MultiplyBy_1_ChangesNothing()
    {
        EditResult result = ValueEditor.MultiplyBy(_rom, _timing.Cells!, [0, 1, 2, 3, 4, 5], 1);

        Assert.Equal(new EditResult(Changed: 0), result);
        Assert.False(_rom.HasUnsavedChanges);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void MultiplyBy_SomethingThatIsntANumber_IsRefused_AndChangesNothing(double factor)
    {
        var error = Assert.Throws<ArgumentException>(() => ValueEditor.MultiplyBy(_rom, _timing.Cells!, [4], factor));

        Assert.Equal("Multiply by a number, like 1.1 for 10% more.", error.Message);
        Assert.False(_rom.HasUnsavedChanges);
    }

    [Fact]
    public void MultiplyBy_0OrAMinusFactor_IsTaken_AsAnyValueCanBeSet()
    {
        ValueEditor.MultiplyBy(_rom, _timing.Cells!, [4], 0);
        ValueEditor.MultiplyBy(_rom, _timing.Cells!, [1], -1);

        Assert.Equal([0, -5, 10, 15, 0, 25], Values(_timing.Cells!));
    }

    [Fact]
    public void Step_UsesTheFineOrCoarseIncrement()
    {
        ValueEditor.Step(_rom, _timing.Cells!, [3], steps: 1, coarse: true);   // coarse is 2
        ValueEditor.Step(_rom, _timing.Cells!, [5], steps: -2, coarse: true);

        Assert.Equal([0, 5, 10, 17, 20, 21], Values(_timing.Cells!));
    }

    [Fact]
    public void Step_SmallerThanWhatTheRomCanStore_StillMovesOneStoredStep()
    {
        // The fine increment is 0.2, but the stored numbers go up in 0.5 degrees, so 0.2 would
        // round back to where it was.
        ValueEditor.Step(_rom, _timing.Cells!, [1], steps: 1, coarse: false);
        ValueEditor.Step(_rom, _timing.Cells!, [2], steps: -1, coarse: false);

        Assert.Equal([0, 5.5, 9.5, 15, 20, 25], Values(_timing.Cells!));
    }

    [Fact]
    public void Step_WhereABiggerStoredNumberIsASmallerValue_StillGoesTheRightWay()
    {
        // value = 100 - stored, so the value goes down as the stored number goes up. The fine
        // increment, 0.2, is less than one stored step (1).
        var definition = new DefinitionRom
        {
            Tables =
            [
                new DefinitionTable
                {
                    Type = "2D",
                    Name = "Falling",
                    StorageAddress = "0",
                    SizeY = 2,
                    Scalings = [new DefinitionScaling { Expression = "100-x", ToByte = "100-x", FineIncrement = 0.2, CoarseIncrement = 1 }],
                },
            ],
        };
        byte[] bytes = new byte[16];
        bytes[0] = 50;
        bytes[1] = 50;
        var rom = new ThirtyTwoBitRom("falling.bin", bytes, TableResolver.Resolve([definition], bytes.Length).Tables);
        StoredValues falling = rom.FindTable("Falling")!.Cells!;

        ValueEditor.Step(rom, falling, [0], steps: 1, coarse: false);
        ValueEditor.Step(rom, falling, [1], steps: -1, coarse: false);

        Assert.Equal(51, rom.ReadValue(falling, 0));
        Assert.Equal(49, rom.ReadValue(falling, 1));
    }

    [Fact]
    public void AValueThatDoesntFit_IsClampedAndCounted()
    {
        // Stored as uint8: (x+10)/.5 can't go over 255, which is 117.5 degrees, or under 0, which is -10.
        EditResult result = ValueEditor.Set(_rom, _timing.Cells!, [0, 1], 500);
        Assert.Equal(new EditResult(Changed: 2, Clamped: 2), result);
        Assert.Equal(117.5, _rom.ReadValue(_timing.Cells!, 0));

        ValueEditor.Add(_rom, _timing.Cells!, [2], -100);
        Assert.Equal(-10, _rom.ReadValue(_timing.Cells!, 2));
    }

    [Fact]
    public void AnAxis_IsEditedTheSameWay()
    {
        StoredValues speed = _timing.YAxis!.Values!;   // rpm, x*2, stored as uint16

        ValueEditor.Set(_rom, speed, [1], 2500);
        ValueEditor.Step(_rom, speed, [0], steps: 1, coarse: false);

        Assert.Equal([1050, 2500], Values(speed));
    }

    [Fact]
    public void Paste_FillsFromTheTopLeftCell_LeavingEmptyOnesAlone()
    {
        EditResult result = ValueEditor.Paste(_rom, _timing.Cells!, width: 3, firstIndex: 1, [["1", ""], ["2.5", "3"]]);

        Assert.Equal(new EditResult(Changed: 3), result);
        Assert.Equal([0, 1, 10, 15, 2.5, 3], Values(_timing.Cells!));
    }

    [Fact]
    public void Paste_PastTheEdge_PastesWhatFits_AndCountsTheRest()
    {
        EditResult result = ValueEditor.Paste(_rom, _timing.Cells!, width: 3, firstIndex: 2, [["1", "2"], ["3", "4"], ["5", "6"]]);

        Assert.Equal(new EditResult(Changed: 2, LeftOut: 4), result);
        Assert.Equal([0, 5, 1, 15, 20, 3], Values(_timing.Cells!));
    }

    [Fact]
    public void Paste_AColumnIntoARow_GoesAlongTheRow()
    {
        StoredValues row = _rom.FindTable("Sample Row")!.Cells!;   // a 2D table: one row of 3

        EditResult result = ValueEditor.Paste(_rom, row, width: 3, firstIndex: 1, [["7"], ["8"], ["9"]]);

        Assert.Equal(new EditResult(Changed: 2, LeftOut: 1), result);
        Assert.Equal([1, 7, 8], Values(row));
    }

    [Fact]
    public void Paste_SomethingThatIsntANumber_PastesNothing()
    {
        var ex = Assert.Throws<FormatException>(() =>
            ValueEditor.Paste(_rom, _timing.Cells!, width: 3, firstIndex: 0, [["1", "lots"]]));

        Assert.Equal("\"lots\" isn't a number, so nothing was pasted.", ex.Message);
        Assert.False(_rom.HasUnsavedChanges);
    }

    [Fact]
    public void ATableWithoutAToByteFormula_CantBeEdited()
    {
        StoredValues readOnly = _rom.FindTable("Sample Read Only")!.Cells!;

        Assert.Throws<InvalidOperationException>(() => ValueEditor.Set(_rom, readOnly, [0], 1));
    }

    [Fact]
    public void ACellThatIsntInTheTable_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ValueEditor.Set(_rom, _timing.Cells!, [6], 1));
    }

    // How each of Sample Timing's 6 cells is shown: value × Factor + Added.
    private static List<FactorAndAdded> ShownAs(params (double Factor, double Added)[] cells)
    {
        var shownAs = new List<FactorAndAdded>();
        foreach ((double factor, double added) in cells)
        {
            shownAs.Add(new FactorAndAdded(factor, added));
        }
        return shownAs;
    }

    [Fact]
    public void Set_ThroughAFactorAndAnAddedAmount_StoresWhatShowsAsTheValueWanted()
    {
        // Cell 0 is shown as value × 2 + 4, so 30 needs a value of 13. Cell 1 is shown as it is.
        List<FactorAndAdded> shownAs = ShownAs((2, 4), (1, 0), (1, 0), (1, 0), (1, 0), (1, 0));

        EditResult result = ValueEditor.Set(_rom, _timing.Cells!, [0, 1], 30, shownAs);

        Assert.Equal(new EditResult(Changed: 2), result);
        Assert.Equal([13, 30, 10, 15, 20, 25], Values(_timing.Cells!));
    }

    [Fact]
    public void Add_AndStep_ThroughAFactor_WorkFromTheValueAsShown()
    {
        // Cell 1 is 5, shown as 5 × 2 + 4 = 14. Adding 2 makes it 16: a value of 6.
        List<FactorAndAdded> shownAs = ShownAs((1, 0), (2, 4), (1, 0), (1, 0), (1, 0), (1, 0));

        ValueEditor.Add(_rom, _timing.Cells!, [1], 2, shownAs);
        Assert.Equal(6, _rom.ReadValue(_timing.Cells!, 1));

        // A coarse step of 2 shown is 1 stored.
        ValueEditor.Step(_rom, _timing.Cells!, [1], steps: 1, coarse: true, shownAs);
        Assert.Equal(7, _rom.ReadValue(_timing.Cells!, 1));
    }

    [Fact]
    public void ThroughAFactor_AValueThatDoesntFit_IsStillClamped()
    {
        // (1000 - 4) ÷ 2 = 498, past the 117.5 the cell can hold.
        List<FactorAndAdded> shownAs = ShownAs((2, 4), (1, 0), (1, 0), (1, 0), (1, 0), (1, 0));

        EditResult result = ValueEditor.Set(_rom, _timing.Cells!, [0], 1000, shownAs);

        Assert.Equal(new EditResult(Changed: 1, Clamped: 1), result);
        Assert.Equal(117.5, _rom.ReadValue(_timing.Cells!, 0));
    }

    [Fact]
    public void ACellShownTimes0OrLess_IsLeftAsItIs_AndCounted_AndTheRestIsOneUndoStep()
    {
        // Cell 0 is shown times 0, cell 1 times -1; cells 2 and 3 can be changed.
        List<FactorAndAdded> shownAs = ShownAs((0, 4), (-1, 0), (1, 0), (2, 0), (1, 0), (1, 0));

        EditResult result = ValueEditor.Set(_rom, _timing.Cells!, [0, 1, 2, 3], 20, shownAs);

        Assert.Equal(new EditResult(Changed: 2, Unreachable: 2), result);
        Assert.Equal([0, 5, 20, 10, 20, 25], Values(_timing.Cells!));

        _rom.Undo();
        Assert.Equal([0, 5, 10, 15, 20, 25], Values(_timing.Cells!));
        Assert.False(_rom.CanUndo);
    }

    [Theory]
    [InlineData(0.004, false)]
    [InlineData(0.0999, false)]
    [InlineData(0.1, true)]
    public void OnAWholeNumberBase_ACellShownTimesLessThanATenth_IsLeftAsItIs(double factor, bool changed)
    {
        // Cell 0 is 0, stored as whole numbers of half a degree. 2 through a factor of 0.1 is 20.
        List<FactorAndAdded> shownAs = ShownAs((factor, 0), (1, 0), (1, 0), (1, 0), (1, 0), (1, 0));

        EditResult result = ValueEditor.Set(_rom, _timing.Cells!, [0], 2, shownAs);

        if (changed)
        {
            Assert.Equal(new EditResult(Changed: 1), result);
            Assert.Equal(20, _rom.ReadValue(_timing.Cells!, 0));
        }
        else
        {
            Assert.Equal(new EditResult(Changed: 0, Unreachable: 1), result);
            Assert.False(_rom.HasUnsavedChanges);
        }
    }

    [Theory]
    [InlineData(double.NaN, 0)]
    [InlineData(1, double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity, 0)]
    public void ACellWhoseFactorOrAddedIsntANumber_RefusesTheWholeEdit(double factor, double added)
    {
        List<FactorAndAdded> shownAs = ShownAs((1, 0), (factor, added), (1, 0), (1, 0), (1, 0), (1, 0));

        var error = Assert.Throws<ArgumentException>(() => ValueEditor.Set(_rom, _timing.Cells!, [0, 1], 2, shownAs));

        Assert.Equal("A part's value isn't a number there, so nothing was changed.", error.Message);
        Assert.False(_rom.HasUnsavedChanges);
    }

    [Fact]
    public void Paste_ThroughAFactor_SkipsCellsShownTimes0()
    {
        List<FactorAndAdded> shownAs = ShownAs((0, 0), (1, 1), (1, 0), (1, 0), (1, 0), (1, 0));

        EditResult result = ValueEditor.Paste(_rom, _timing.Cells!, width: 3, firstIndex: 0, [["7", "8"]], shownAs);

        Assert.Equal(new EditResult(Changed: 1, Unreachable: 1), result);
        Assert.Equal([0, 7, 10, 15, 20, 25], Values(_timing.Cells!));
    }

    [Fact]
    public void SetSwitch_WritesTheStatesBytes()
    {
        TableDefinition sampleSwitch = _rom.FindTable("sample switch")!;

        Assert.Equal(new EditResult(Changed: 1), ValueEditor.SetSwitch(_rom, sampleSwitch, "off"));
        Assert.Equal("off", _rom.SwitchState(sampleSwitch));
        Assert.Equal(new EditResult(Changed: 0), ValueEditor.SetSwitch(_rom, sampleSwitch, "off"));
        Assert.Throws<ArgumentException>(() => ValueEditor.SetSwitch(_rom, sampleSwitch, "maybe"));
    }

    [Fact]
    public void SetSwitch_OnTheChecksumTable_IsRefused()
    {
        Assert.Throws<InvalidOperationException>(() => ValueEditor.SetSwitch(_rom, _rom.FindTable("Checksum Fix")!, "on"));
    }

    // A made-up ROM with one row of two uint8 values, stored as first and second (10 unless
    // given), with the scaling's formulas and limits given.
    private static (RomImage Rom, StoredValues Values) RomWithLimits(string expression, string toByte, double? min, double? max,
        byte first = 10, byte second = 10)
    {
        var definition = new DefinitionRom
        {
            Tables =
            [
                new DefinitionTable
                {
                    Type = "2D",
                    Name = "Limited",
                    StorageAddress = "0",
                    SizeY = 2,
                    Scalings = [new DefinitionScaling { Expression = expression, ToByte = toByte, FineIncrement = 1, CoarseIncrement = 5, Min = min, Max = max }],
                },
            ],
        };
        byte[] bytes = new byte[16];
        bytes[0] = first;
        bytes[1] = second;
        var rom = new ThirtyTwoBitRom("limited.bin", bytes, TableResolver.Resolve([definition], bytes.Length).Tables);
        return (rom, rom.FindTable("Limited")!.Cells!);
    }

    [Fact]
    public void AValuePastTheDefinitionsMaxOrMin_IsKeptAtIt_AndCountedAsClamped()
    {
        // x*0.5 in a uint8 could go from 0 to 127.5; the definition allows only 2 to 10.
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.5", "x/0.5", min: 2, max: 10);

        Assert.Equal(new EditResult(Changed: 1, Clamped: 1), ValueEditor.Set(rom, values, [0], 50));
        Assert.Equal(new EditResult(Changed: 1, Clamped: 1), ValueEditor.Set(rom, values, [1], 0));

        Assert.Equal(10, rom.ReadValue(values, 0));
        Assert.Equal(2, rom.ReadValue(values, 1));
    }

    [Fact]
    public void AValueInsideTheDefinitionsLimits_IsNotCountedAsClamped()
    {
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.5", "x/0.5", min: 2, max: 10);

        Assert.Equal(new EditResult(Changed: 2), ValueEditor.Set(rom, values, [0, 1], 10));
    }

    [Fact]
    public void AMaxBetweenTwoStoredSteps_IsNeverGonePast()
    {
        // In steps of 0.35, the nearest to 10 is 10.15 (stored 29), which is past the max, so
        // the step below it, 9.8 (stored 28), is used.
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.35", "x/0.35", min: null, max: 10);

        EditResult result = ValueEditor.Set(rom, values, [0], 20);

        Assert.Equal(new EditResult(Changed: 1, Clamped: 1), result);
        Assert.Equal(28, rom.ReadStored(values, 0));
    }

    [Fact]
    public void Stepping_AValueAtTheMax_LeavesItThere()
    {
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.5", "x/0.5", min: null, max: 5);

        EditResult result = ValueEditor.Step(rom, values, [0], steps: 1, coarse: false);

        Assert.Equal(new EditResult(Changed: 0, Clamped: 1), result);
        Assert.Equal(5, rom.ReadValue(values, 0));
    }

    [Fact]
    public void MultiplyBy_AndAdd_PastTheLimits_AreKeptInside()
    {
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.5", "x/0.5", min: 2, max: 10);

        Assert.Equal(2, ValueEditor.MultiplyBy(rom, values, [0, 1], 0.01).Clamped);
        Assert.Equal(2, rom.ReadValue(values, 0));
        Assert.Equal(2, ValueEditor.Add(rom, values, [0, 1], 100).Clamped);
        Assert.Equal(10, rom.ReadValue(values, 1));
    }

    [Fact]
    public void AMinEqualToTheMax_HoldsEveryValueThere()
    {
        // Stored 8 shows as 4, so the cells start at the limit.
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.5", "x/0.5", min: 4, max: 4, first: 8, second: 8);

        ValueEditor.Set(rom, values, [0], 9);
        ValueEditor.Set(rom, values, [1], 0);

        Assert.Equal(4, rom.ReadValue(values, 0));
        Assert.Equal(4, rom.ReadValue(values, 1));
    }

    [Fact]
    public void ACellWhoseValueIsntANumber_WithLimitsCloserThanOneStep_IsLeftAsItWas_AndCountedApart()
    {
        // No stored number gives a value between 10.2 and 10.3 in steps of 0.35 (10.15 and 10.5
        // are either side). The formula makes stored 10 not a number, so the cell has no value
        // of its own that could count as inside.
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.35*(x-10)/(x-10)", "x/0.35", min: 10.2, max: 10.3);

        EditResult result = ValueEditor.Set(rom, values, [0], 50);

        Assert.Equal(new EditResult(Changed: 0, NotKeptInsideLimits: 1), result);
        Assert.Equal(10, rom.ReadStored(values, 0));
        Assert.False(rom.HasUnsavedChanges);
    }

    [Fact]
    public void ValuesAlreadyPastTheLimits_AreLeftAlone_ByOpeningAndByEditsThatDontMoveThem()
    {
        // Stored 10 shows as 5, past the max of 3.
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.5", "x/0.5", min: null, max: 3);

        Assert.Equal(5, rom.ReadValue(values, 0));
        Assert.False(rom.HasUnsavedChanges);

        Assert.Equal(new EditResult(Changed: 0), ValueEditor.Add(rom, values, [0, 1], 0));
        Assert.Equal(new EditResult(Changed: 0), ValueEditor.Paste(rom, values, width: 2, firstIndex: 0, [["5", "5"]]));
        Assert.False(rom.HasUnsavedChanges);
    }

    [Fact]
    public void MultiplyingBy1_ACellPastTheMax_LeavesItsBytesAsTheyWere()
    {
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.5", "x/0.5", min: null, max: 3);

        EditResult result = ValueEditor.MultiplyBy(rom, values, [0, 1], 1);

        Assert.Equal(new EditResult(Changed: 0), result);
        Assert.Equal(10, rom.ReadStored(values, 0));
        Assert.False(rom.HasUnsavedChanges);
    }

    [Fact]
    public void Stepping_ACellPastTheMax_CanMoveItBackInwards_ButNotFurtherOut()
    {
        // Stored 240 shows as 120, past the max of 100.
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.5", "x/0.5", min: null, max: 100, first: 240, second: 240);

        Assert.Equal(new EditResult(Changed: 1), ValueEditor.Step(rom, values, [0], steps: -1, coarse: false));
        Assert.Equal(119, rom.ReadValue(values, 0));

        Assert.Equal(new EditResult(Changed: 0, Clamped: 1), ValueEditor.Step(rom, values, [1], steps: 1, coarse: false));
        Assert.Equal(120, rom.ReadValue(values, 1));
    }

    [Fact]
    public void TypingPastTheMax_StopsAtTheCellsOwnValue_IfItWasAlreadyPastIt_OrElseAtTheMax()
    {
        // The first shows as 120, past the max of 100; the second as 50, inside it.
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.5", "x/0.5", min: null, max: 100, first: 240, second: 100);

        EditResult result = ValueEditor.Set(rom, values, [0, 1], 150);

        Assert.Equal(new EditResult(Changed: 1, Clamped: 2), result);
        Assert.Equal(120, rom.ReadValue(values, 0));
        Assert.Equal(100, rom.ReadValue(values, 1));
    }

    [Fact]
    public void CopyingFromACompareRom_CopiesValuesPastTheLimits_Exactly()
    {
        // Mine shows 1 and 1; the other ROM has 10 (past the max of 3) and 2.
        (RomImage rom, _) = RomWithLimits("x*0.5", "x/0.5", min: null, max: 3, first: 2, second: 2);
        (RomImage otherRom, _) = RomWithLimits("x*0.5", "x/0.5", min: null, max: 3, first: 20, second: 4);
        var other = new ComparedRom(otherRom, "other.bin", "MADE0001", "a made-up car");
        TableDefinition mine = rom.FindTable("Limited")!;
        TableDefinition theirs = otherRom.FindTable("Limited")!;

        EditResult result = TableCopier.CopyTable(rom, mine, other, theirs, interpolate: false);

        Assert.Equal(new EditResult(Changed: 2), result);
        Assert.Equal(new byte[] { 20, 4 }, rom.ReadBytes(0, 2));

        rom.Undo();
        TableCopier.CopySelection(rom, mine, "cells", [0], other, theirs, interpolate: false);
        Assert.Equal(new byte[] { 20, 2 }, rom.ReadBytes(0, 2));
    }

    [Fact]
    public void Limits_OnAFloatTable_KeepItsValuesInside()
    {
        StorageType storage = StorageType.Parse("float", "big");
        var values = new StoredValues(0, 2, storage, new Scaling("AFR", "x", "x", "0.00", 0.1, 1, Min: 10, Max: 14.7));
        byte[] bytes = new byte[8];
        storage.ToBytes(12).CopyTo(bytes, 0);
        storage.ToBytes(12).CopyTo(bytes, 4);
        var rom = new ThirtyTwoBitRom("floats.bin", bytes, []);

        Assert.Equal(new EditResult(Changed: 1, Clamped: 1), ValueEditor.Set(rom, values, [0], 20));
        Assert.Equal(new EditResult(Changed: 1, Clamped: 1), ValueEditor.Set(rom, values, [1], 3));

        Assert.Equal(14.7, rom.ReadValue(values, 0), precision: 5);
        Assert.Equal(10, rom.ReadValue(values, 1));
    }

    [Fact]
    public void Limits_OnAnAxis_KeepItsValuesInside()
    {
        // An axis of three uint8 values, 0 to 255, which the definition allows only 20 to 200.
        var axisValues = new StoredValues(0, 3, StorageType.Parse("uint8", "big"), new Scaling("kph", "x", "x", "0", 1, 10, Min: 20, Max: 200));
        var rom = new ThirtyTwoBitRom("axis.bin", [50, 100, 150, 0], []);

        EditResult result = ValueEditor.Add(rom, axisValues, [0, 1, 2], 100);

        Assert.Equal(new EditResult(Changed: 3, Clamped: 1), result);
        Assert.Equal(new List<double> { 150, 200, 200 }, rom.ReadAllValues(axisValues));
    }

    [Fact]
    public void ALimitThatCantBeStored_ChangesNothing_AndSaysItsTheDefinitionsLimit()
    {
        // The formula back to a stored number isn't a number at 10, the max.
        (RomImage rom, StoredValues values) = RomWithLimits("x", "x+0/(x-10)", min: null, max: 10, first: 4, second: 4);

        var ex = Assert.Throws<ArgumentException>(() => ValueEditor.Set(rom, values, [0], 50));

        Assert.Equal("The definition's max can't be stored in this table, so nothing was changed.", ex.Message);
        Assert.False(rom.HasUnsavedChanges);
    }

    [Fact]
    public void Limits_WhereABiggerStoredNumberIsASmallerValue_StillKeepTheValueInside()
    {
        // value = 100 - stored, so the largest value has the smallest stored number.
        (RomImage rom, StoredValues values) = RomWithLimits("100-x", "100-x", min: 80, max: 95);

        ValueEditor.Set(rom, values, [0], 99);
        ValueEditor.Set(rom, values, [1], 50);

        Assert.Equal(95, rom.ReadValue(values, 0));
        Assert.Equal(80, rom.ReadValue(values, 1));
    }

    [Fact]
    public void IgnoringLimits_SetAboveTheMaxOrBelowTheMin_StoresWhatWasTyped_AndCountsIt()
    {
        // x*0.5 in a uint8 could go from 0 to 127.5; the definition allows only 2 to 10.
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.5", "x/0.5", min: 2, max: 10);

        Assert.Equal(new EditResult(Changed: 1, PastLimits: 1), ValueEditor.Set(rom, values, [0], 50, ignoreLimits: true));
        Assert.Equal(new EditResult(Changed: 1, PastLimits: 1), ValueEditor.Set(rom, values, [1], 0.5, ignoreLimits: true));

        Assert.Equal(50, rom.ReadValue(values, 0));
        Assert.Equal(0.5, rom.ReadValue(values, 1));
    }

    [Fact]
    public void IgnoringLimits_PastWhatTheStorageCanHold_IsStillClampedToIt()
    {
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.5", "x/0.5", min: 2, max: 10);

        EditResult result = ValueEditor.Set(rom, values, [0, 1], 500, ignoreLimits: true);

        Assert.Equal(new EditResult(Changed: 2, Clamped: 2, PastLimits: 2), result);
        Assert.Equal(255, rom.ReadStored(values, 0));
        Assert.Equal(127.5, rom.ReadValue(values, 1));
    }

    [Fact]
    public void IgnoringLimits_OnAFloatTable_KeepsToWhatAFloatCanHold()
    {
        StorageType storage = StorageType.Parse("float", "big");
        var values = new StoredValues(0, 2, storage, new Scaling("AFR", "x", "x", "0.00", 0.1, 1, Min: 10, Max: 14.7));
        byte[] bytes = new byte[8];
        storage.ToBytes(12).CopyTo(bytes, 0);
        storage.ToBytes(12).CopyTo(bytes, 4);
        var rom = new ThirtyTwoBitRom("floats.bin", bytes, []);

        Assert.Equal(new EditResult(Changed: 1, PastLimits: 1), ValueEditor.Set(rom, values, [0], 20, ignoreLimits: true));
        Assert.Equal(new EditResult(Changed: 1, Clamped: 1, PastLimits: 1), ValueEditor.Set(rom, values, [1], 1e40, ignoreLimits: true));

        Assert.Equal(20, rom.ReadValue(values, 0));
        Assert.Equal(float.MaxValue, rom.ReadValue(values, 1));
    }

    [Fact]
    public void IgnoringLimits_AMinEqualToTheMax_NoLongerHoldsTheValues()
    {
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.5", "x/0.5", min: 4, max: 4, first: 8, second: 8);

        ValueEditor.Set(rom, values, [0], 9, ignoreLimits: true);
        ValueEditor.Add(rom, values, [1], -3, ignoreLimits: true);

        Assert.Equal(9, rom.ReadValue(values, 0));
        Assert.Equal(1, rom.ReadValue(values, 1));
    }

    [Fact]
    public void IgnoringLimits_SteppingAndMultiplying_GoPastTheMax()
    {
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.5", "x/0.5", min: null, max: 5);

        Assert.Equal(new EditResult(Changed: 1, PastLimits: 1), ValueEditor.Step(rom, values, [0], steps: 1, coarse: false, ignoreLimits: true));
        Assert.Equal(new EditResult(Changed: 1, PastLimits: 1), ValueEditor.MultiplyBy(rom, values, [1], 2, ignoreLimits: true));

        Assert.Equal(6, rom.ReadValue(values, 0));
        Assert.Equal(10, rom.ReadValue(values, 1));
    }

    [Fact]
    public void IgnoringLimits_APaste_GoesPastTheMax()
    {
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.5", "x/0.5", min: null, max: 5);

        EditResult result = ValueEditor.Paste(rom, values, width: 2, firstIndex: 0, [["8", "3"]], ignoreLimits: true);

        Assert.Equal(new EditResult(Changed: 2, PastLimits: 1), result);
        Assert.Equal(8, rom.ReadValue(values, 0));
        Assert.Equal(3, rom.ReadValue(values, 1));
    }

    [Fact]
    public void IgnoringLimits_CountsOnlyChangedCellsThatEndUpPastALimit()
    {
        // Both start at 5, past the max of 3. One is set to 5 again, so it doesn't change; the
        // other is set to 2, inside the max.
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.5", "x/0.5", min: null, max: 3);

        EditResult unchanged = ValueEditor.Set(rom, values, [0], 5, ignoreLimits: true);
        EditResult movedInside = ValueEditor.Set(rom, values, [1], 2, ignoreLimits: true);

        Assert.Equal(new EditResult(Changed: 0), unchanged);
        Assert.Equal(new EditResult(Changed: 1), movedInside);
    }

    [Fact]
    public void IgnoringLimits_ACellWhoseLimitsAreCloserThanOneStep_CanStillBeChanged()
    {
        // The formula is x*0.35, but stored 10 isn't a number ((x-10)/(x-10) is 0/0 there). No
        // stored number lands between 10.2 and 10.3 (29 is 10.15, 30 is 10.5), so with the limits
        // kept to, this cell is left as it was. 7 is stored as 20.
        (RomImage rom, StoredValues values) = RomWithLimits("x*0.35*(x-10)/(x-10)", "x/0.35", min: 10.2, max: 10.3);

        EditResult result = ValueEditor.Set(rom, values, [0], 7, ignoreLimits: true);

        Assert.Equal(new EditResult(Changed: 1, PastLimits: 1), result);
        Assert.Equal(20, rom.ReadStored(values, 0));
    }
}
