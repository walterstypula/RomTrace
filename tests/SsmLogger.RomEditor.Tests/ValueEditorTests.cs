namespace SsmLogger.RomEditor.Tests;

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
    public void Add_And_MultiplyPercent_WorkFromEachCellsOwnValue()
    {
        ValueEditor.Add(_rom, _timing.Cells!, [1, 2], 1.5);
        Assert.Equal([0, 6.5, 11.5, 15, 20, 25], Values(_timing.Cells!));

        ValueEditor.MultiplyPercent(_rom, _timing.Cells!, [4, 5], 110);
        Assert.Equal([0, 6.5, 11.5, 15, 22, 27.5], Values(_timing.Cells!));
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
        var rom = new RomImage("falling.bin", bytes, TableResolver.Resolve([definition], bytes.Length).Tables);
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
}
