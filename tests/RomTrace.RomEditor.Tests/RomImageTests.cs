namespace RomTrace.RomEditor.Tests;

public sealed class RomImageTests : IDisposable
{
    private readonly TestRom _testRom = new();
    private readonly RomImage _rom;
    private readonly TableDefinition _timing;

    public RomImageTests()
    {
        _rom = _testRom.Open();
        _timing = _rom.FindTable("Sample Timing")!;
    }

    public void Dispose() => _testRom.Dispose();

    private double Cell(int index) => _rom.ReadValue(_timing.Cells!, index);

    [Fact]
    public void ItsLength_IsTheFilesSize() => Assert.Equal(1024, _rom.Length);

    [Fact]
    public void ANewlyOpenedRom_HasNothingChanged()
    {
        Assert.False(_rom.HasUnsavedChanges);
        Assert.False(_rom.CanUndo);
        Assert.False(_rom.CanRedo);
        Assert.False(_rom.IsModified(_timing));
    }

    [Fact]
    public void AChange_MarksTheCellAndTheTable_AndKeepsTheOriginalValue()
    {
        ValueEditor.Set(_rom, _timing.Cells!, [2], 12);

        Assert.True(_rom.HasUnsavedChanges);
        Assert.True(_rom.IsModified(_timing));
        Assert.False(_rom.IsModified(_rom.FindTable("Sample Limit")!));
        Assert.True(_rom.IsChanged(_timing.Cells!, 2));
        Assert.False(_rom.IsChanged(_timing.Cells!, 1));
        Assert.Equal(12, Cell(2));
        Assert.Equal(10, _rom.ReadOriginalValue(_timing.Cells!, 2));
    }

    [Fact]
    public void ReadAllOriginalValues_GivesTheFilesValues_AfterAChange()
    {
        ValueEditor.Set(_rom, _timing.Cells!, [2, 4], 12);

        Assert.Equal([0, 5, 10, 15, 20, 25], _rom.ReadAllOriginalValues(_timing.Cells!));
        Assert.Equal([0, 5, 12, 15, 12, 25], _rom.ReadAllValues(_timing.Cells!));
    }

    [Fact]
    public void AChangeToAnAxis_MarksTheTableToo()
    {
        ValueEditor.Set(_rom, _timing.XAxis!.Values!, [0], 0.75);

        Assert.True(_rom.IsModified(_timing));
    }

    [Fact]
    public void UndoAndRedo_GoBackAndForwardAWholeEditAtATime()
    {
        ValueEditor.Set(_rom, _timing.Cells!, [0, 1], 1);
        ValueEditor.Add(_rom, _timing.Cells!, [1], 2);

        _rom.Undo();
        Assert.Equal([1, 1], [Cell(0), Cell(1)]);
        Assert.True(_rom.CanRedo);

        _rom.Undo();
        Assert.Equal([0, 5], [Cell(0), Cell(1)]);
        Assert.False(_rom.CanUndo);
        Assert.False(_rom.HasUnsavedChanges);
        Assert.False(_rom.IsModified(_timing));

        _rom.Redo();
        _rom.Redo();
        Assert.Equal([1, 3], [Cell(0), Cell(1)]);
        Assert.False(_rom.CanRedo);
    }

    [Fact]
    public void ANewEditAfterUndo_CantBeRedoneOver()
    {
        ValueEditor.Set(_rom, _timing.Cells!, [0], 1);
        _rom.Undo();
        ValueEditor.Set(_rom, _timing.Cells!, [0], 2);

        Assert.False(_rom.CanRedo);
    }

    [Fact]
    public void ANewEditAfterUndo_IsTheOneNamedByUndoAndRedo()
    {
        ValueEditor.Set(_rom, _timing.Cells!, [0], 1, tableName: "First Table");
        _rom.Undo();
        ValueEditor.Set(_rom, _timing.Cells!, [0], 2, tableName: "Second Table");

        Assert.Equal("Second Table", _rom.Undo());
        Assert.Equal("Second Table", _rom.Redo());
    }

    [Fact]
    public void AnEditThatChangesNothing_IsntAnUndoStep()
    {
        ValueEditor.Set(_rom, _timing.Cells!, [1], 5);

        Assert.False(_rom.CanUndo);
    }

    [Fact]
    public void ChangingAValueBack_LeavesNothingUnsaved()
    {
        ValueEditor.Set(_rom, _timing.Cells!, [1], 6);
        ValueEditor.Set(_rom, _timing.Cells!, [1], 5);

        Assert.False(_rom.HasUnsavedChanges);
        Assert.True(_rom.CanUndo);
    }

    [Fact]
    public void UndoAndRedo_GiveWhatEachStepChanged()
    {
        ValueEditor.Set(_rom, _timing.Cells!, [0], 1, tableName: "Sample Timing");
        _rom.Apply([new ByteEdit(0x1C0, [1], [2])], "Sample Row");

        Assert.Equal("Sample Row", _rom.Undo());
        Assert.Equal("Sample Timing", _rom.Undo());
        Assert.Null(_rom.Undo()); // nothing left to undo

        Assert.Equal("Sample Timing", _rom.Redo());
        Assert.Equal("Sample Row", _rom.Redo());
        Assert.Null(_rom.Redo()); // nothing left to redo
    }

    [Fact]
    public void AnEditThatChangesNothing_LeavesTheLastStepsNameAlone()
    {
        ValueEditor.Set(_rom, _timing.Cells!, [0], 1, tableName: "Sample Timing");
        _rom.Apply([], "Sample Row");

        Assert.Equal("Sample Timing", _rom.Undo());
    }
}
