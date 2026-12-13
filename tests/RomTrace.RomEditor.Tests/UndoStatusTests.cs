namespace RomTrace.RomEditor.Tests;

/// <summary>
/// What the status says after an undo or a redo: which table it changed, as that table's tab
/// can be behind another.
/// </summary>
/// <remarks>
/// "Sample Total" is a combined table: Sample Timing with Sample Advance added.
/// </remarks>
public sealed class UndoStatusTests : IDisposable
{
    private readonly TestRom _testRom = new();
    private readonly RomSession _session;
    private readonly List<RomMessage> _sent = [];

    public UndoStatusTests()
    {
        _testRom.Write("test.bin");
        string recipesPath = Path.Combine(_testRom.Folder, Recipes.FileName);
        File.WriteAllText(recipesPath, """
            { "stacks": [ { "name": "Sample Total", "base": ["Sample Timing"], "advance": ["Sample Advance"] } ] }
            """);
        _session = new RomSession(() => _testRom.DefinitionFolder, TestRom.DefinitionFormats, recipesPath: recipesPath);
        _session.Send += _sent.Add;
    }

    public void Dispose() => _testRom.Dispose();

    private RomStateMessage LastState => _sent.OfType<RomStateMessage>().Last();

    private Task OpenRomAsync() => _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, "test.bin")));

    private async Task OpenTableAsync(string name) => await _session.RunAsync(new RomCommand("rom.openTable", Table: name));

    // The other ROM differs in Sample Timing's first cell and first X axis value, and its switch is off.
    private async Task CompareAsync()
    {
        byte[] other = TestRom.Bytes();
        other[0x100] = 22;
        other[0xE1] = 0x10;
        other[0x1A1] = 0;
        _testRom.Write("other.bin", other);
        await _session.RunAsync(new RomCommand("rom.openCompare", File: Path.Combine(_testRom.Folder, "other.bin")));
    }

    // Undoes the one change made, then redoes it, and checks what the status says of each.
    private async Task AssertUndoAndRedoNameAsync(string whatChanged)
    {
        Assert.Empty(_sent.OfType<RomErrorMessage>());
        Assert.True(LastState.CanUndo);

        await _session.RunAsync(new RomCommand("rom.undo"));
        Assert.Equal($"Undid the change to {whatChanged}.", LastState.Status);
        Assert.False(LastState.CanUndo); // it was one step

        await _session.RunAsync(new RomCommand("rom.redo"));
        Assert.Equal($"Redid the change to {whatChanged}.", LastState.Status);
    }

    public static TheoryData<RomCommand> EveryWayToChangeValues() => new()
    {
        new RomCommand("rom.set", Table: "Sample Timing", Part: "cells", Indexes: [0, 1], Value: "2"),
        new RomCommand("rom.add", Table: "Sample Timing", Part: "cells", Indexes: [1], Amount: 1),
        new RomCommand("rom.multiply", Table: "Sample Timing", Part: "cells", Indexes: [2], Amount: 1.5),
        new RomCommand("rom.step", Table: "Sample Timing", Part: "cells", Indexes: [3], Amount: -1),
        new RomCommand("rom.paste", Table: "Sample Timing", Part: "cells", Indexes: [4], Rows: [["21", "22"]]),
        new RomCommand("rom.set", Table: "Sample Timing", Part: "y", Indexes: [1], Value: "2500"),
    };

    [Theory]
    [MemberData(nameof(EveryWayToChangeValues), DisableDiscoveryEnumeration = true)]
    public async Task ItNamesTheTable_WithAnotherInFront(RomCommand change)
    {
        await OpenRomAsync();
        await OpenTableAsync("Sample Timing");
        await _session.RunAsync(change);
        await OpenTableAsync("Sample Row");

        await AssertUndoAndRedoNameAsync("Sample Timing");
    }

    [Fact]
    public async Task AChangeThroughACombinedTable_NamesItsBaseTable()
    {
        await OpenRomAsync();
        await OpenTableAsync("Sample Total");
        int combinedNumber = _sent.OfType<RomTableMessage>().Last().CombinedNumber!.Value;
        await _session.RunAsync(new RomCommand("rom.set", Table: "Sample Total", Part: "cells", Indexes: [0], Value: "5", CombinedNumber: combinedNumber));

        await AssertUndoAndRedoNameAsync("Sample Timing");
    }

    [Fact]
    public async Task ASwitch_IsNamedAsASwitch()
    {
        await OpenRomAsync();
        await _session.RunAsync(new RomCommand("rom.setSwitch", Table: "sample switch", State: "off"));

        await AssertUndoAndRedoNameAsync("the switch \"sample switch\"");
    }

    [Theory]
    [InlineData("Sample Timing", "Sample Timing", false)]
    [InlineData("Sample Timing", "Sample Timing", true)]
    [InlineData("Sample Total", "Sample Timing", false)]
    [InlineData("Sample Total", "Sample Timing", true)]
    [InlineData("sample switch", "the switch \"sample switch\"", false)]
    public async Task CopyingAWholeTable_NamesTheTableChanged(string table, string whatChanged, bool interpolate)
    {
        await OpenRomAsync();
        await OpenTableAsync(table);
        await CompareAsync();
        int? combinedNumber = _sent.OfType<RomTableMessage>().Last().CombinedNumber;
        await _session.RunAsync(new RomCommand("rom.copyTableFromCompare", Table: table, Interpolate: interpolate, CombinedNumber: combinedNumber));

        await AssertUndoAndRedoNameAsync(whatChanged);
    }

    [Theory]
    [InlineData("Sample Timing", "cells")]
    [InlineData("Sample Timing", "x")]
    [InlineData("Sample Total", "cells")]
    public async Task CopyingPickedValues_NamesTheTableChanged(string table, string part)
    {
        await OpenRomAsync();
        await OpenTableAsync(table);
        await CompareAsync();
        int? combinedNumber = _sent.OfType<RomTableMessage>().Last().CombinedNumber;
        await _session.RunAsync(new RomCommand("rom.copyFromCompare", Table: table, Part: part, Indexes: [0], CombinedNumber: combinedNumber));

        await AssertUndoAndRedoNameAsync("Sample Timing");
    }

    [Fact]
    public async Task WithNothingToUndoOrRedo_ItNamesNothing()
    {
        await OpenRomAsync();

        await _session.RunAsync(new RomCommand("rom.undo"));
        Assert.Equal("Undone.", LastState.Status);

        await _session.RunAsync(new RomCommand("rom.redo"));
        Assert.Equal("Redone.", LastState.Status);
    }
}
