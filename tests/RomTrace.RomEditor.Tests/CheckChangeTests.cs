using RomTrace.Definitions.Json;

namespace RomTrace.RomEditor.Tests;

/// <summary>
/// Other code being asked before the open ROM is changed, and saying no.
/// </summary>
/// <remarks>
/// Sample Timing's cells are 0, 5, 10, 15, 20 and 25 degrees, one byte each from 0x100.
/// </remarks>
public sealed class CheckChangeTests : IDisposable
{
    private const string Timing = "Sample Timing";
    private const string No = "Not that one, so nothing was changed.";
    private static readonly TimeSpan ShortWait = TimeSpan.FromMilliseconds(50);

    private readonly TestRom _testRom = new();
    private readonly RomSession _session;
    private readonly List<RomMessage> _sent = [];
    private readonly List<(IReadOnlyList<ByteEdit> Edits, string? Who)> _asked = [];

    public CheckChangeTests()
    {
        _testRom.Write("test.bin");
        _testRom.Write("other.bin");
        _session = new RomSession(() => _testRom.DefinitionFolder, [new JsonDefinitionFormat()], new FakeFileDialogs());
        _session.Send += _sent.Add;
    }

    public void Dispose() => _testRom.Dispose();

    private RomStateMessage LastState => _sent.OfType<RomStateMessage>().Last();

    private Task OpenRomAsync(string name = "test.bin") =>
        _session.RunAsync(new RomCommand("rom.open", File: Path.Combine(_testRom.Folder, name)));

    private Task UserSetsAsync(int index, string value) =>
        _session.RunAsync(new RomCommand("rom.set", Table: Timing, Part: "cells", Indexes: [index], Value: value, RomNumber: LastState.RomNumber));

    private Task UndoAsync() => _session.RunAsync(new RomCommand("rom.undo"));

    private Task RedoAsync() => _session.RunAsync(new RomCommand("rom.redo"));

    private Task AnnSetsAsync(params double[] values) =>
        _session.EditOpenRomAsync(_session.OpenRomNumber, "Ann", ShortWait, rom =>
        {
            SetCells(rom.Rom, values);
            return new RomEdit<bool>(true, Timing);
        });

    // Each cell on its own, so each is a step of its own for Undo.
    private static void SetCells(RomImage rom, double[] values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            ValueEditor.Set(rom, rom.FindTable(Timing)!.Cells!, [i], values[i], tableName: Timing);
        }
    }

    private Task<List<double>> CellsAsync() =>
        _session.EditOpenRomAsync(_session.OpenRomNumber, null, ShortWait, rom =>
            new RomEdit<List<double>>(rom.Rom.ReadAllValues(rom.Rom.FindTable(Timing)!.Cells!)));

    private string? Allow(IReadOnlyList<ByteEdit> edits, string? who)
    {
        _asked.Add((edits, who));
        return null;
    }

    private string? Refuse(IReadOnlyList<ByteEdit> edits, string? who)
    {
        _asked.Add((edits, who));
        return No;
    }

    // The cells, and whether there's anything to undo and redo.
    private async Task AssertIsAsync(double[] firstCells, bool canUndo, bool canRedo)
    {
        Assert.Equal(firstCells, (await CellsAsync()).Take(firstCells.Length));
        Assert.Equal(canUndo, LastState.CanUndo);
        Assert.Equal(canRedo, LastState.CanRedo);
    }

    private void AssertToldWhy()
    {
        RomErrorMessage error = Assert.Single(_sent.OfType<RomErrorMessage>());
        Assert.Equal(No, error.Text);
    }

    [Fact]
    public async Task ItGetsTheEditsAndWhoMakesThem_ForAChangeAnUndoAndARedo()
    {
        await OpenRomAsync();
        _session.CheckChange = Allow;

        await AnnSetsAsync(1);
        await UndoAsync();
        await RedoAsync();

        Assert.Equal(["Ann", null, null], _asked.Select(asked => asked.Who)); // the user undoes and redoes it
        ByteEdit change = Assert.Single(_asked[0].Edits);
        ByteEdit undo = Assert.Single(_asked[1].Edits);
        ByteEdit redo = Assert.Single(_asked[2].Edits);
        Assert.Equal(0x100, change.Address);
        Assert.NotEqual(change.Before, change.After);
        Assert.Equal(0x100, undo.Address);
        Assert.Equal(change.After, undo.Before);
        Assert.Equal(change.Before, undo.After);
        Assert.Equal(change.After, redo.After);
        await AssertIsAsync([1], canUndo: true, canRedo: false);
    }

    [Fact]
    public void AnUndoOfSeveralEdits_IsAskedAboutBackwards_AsItsMade()
    {
        RomImage rom = _testRom.Open();
        byte[] first = rom.ReadBytes(0x100, 1);
        rom.Apply([new ByteEdit(0x100, first, [1]), new ByteEdit(0x100, [1], [2])], Timing);
        rom.CheckChange = Allow;

        rom.Undo();

        IReadOnlyList<ByteEdit> edits = _asked[0].Edits;
        Assert.Equal([[2], [1]], edits.Select(edit => edit.Before));
        Assert.Equal([[1], first], edits.Select(edit => edit.After));
    }

    [Fact]
    public async Task ItsAskedBeforeAnythingIsTouched()
    {
        await OpenRomAsync();
        RomImage? open = null;
        _session.RomMayHaveChanged += (_, rom) => open = rom;
        await CellsAsync();
        double whenAsked = -1;
        _session.CheckChange = (_, _) =>
        {
            whenAsked = open!.ReadValue(open.FindTable(Timing)!.Cells!, 0);
            return null;
        };

        await UserSetsAsync(0, "1");
        Assert.Equal(0, whenAsked);
        await UndoAsync();
        Assert.Equal(1, whenAsked);
        await RedoAsync();
        Assert.Equal(0, whenAsked);
    }

    [Fact]
    public async Task ARefusedChangeUndoOrRedoByTheUser_SaysWhy_AndLeavesEverythingAsItWas()
    {
        await OpenRomAsync();
        await UserSetsAsync(0, "1");
        await UserSetsAsync(0, "2");
        await UndoAsync();
        _session.CheckChange = Refuse;

        await UserSetsAsync(1, "6");
        AssertToldWhy();
        await AssertIsAsync([1, 5], canUndo: true, canRedo: true);

        _sent.Clear();
        await UndoAsync();
        AssertToldWhy();
        await AssertIsAsync([1, 5], canUndo: true, canRedo: true);

        _sent.Clear();
        await RedoAsync();
        AssertToldWhy();
        await AssertIsAsync([1, 5], canUndo: true, canRedo: true);

        // The same steps are still there to undo and redo, once it's allowed.
        _session.CheckChange = null;
        await RedoAsync();
        await AssertIsAsync([2, 5], canUndo: true, canRedo: false);
        await UndoAsync();
        await UndoAsync();
        await AssertIsAsync([0, 5], canUndo: false, canRedo: true);
    }

    [Fact]
    public async Task ARefusedChangeByOtherCode_IsThrownToIt_AndLeavesEverythingAsItWas()
    {
        await OpenRomAsync();
        await UserSetsAsync(0, "1");
        await UndoAsync();
        _session.CheckChange = Refuse;

        var refused = await Assert.ThrowsAsync<RomEditRefusedException>(() => AnnSetsAsync(3));

        Assert.Equal(No, refused.Message);
        Assert.Equal("Ann", Assert.Single(_asked).Who);
        await AssertIsAsync([0], canUndo: false, canRedo: true);
    }

    [Fact]
    public async Task AChangeRefusedHalfway_IsPutBackWhole_WithWhatCouldBeRedone_AndNobodyIsAskedAboutThat()
    {
        await OpenRomAsync();
        await UserSetsAsync(0, "1");
        await UserSetsAsync(0, "2");
        await UserSetsAsync(0, "3");
        await UndoAsync();
        await UndoAsync();
        _session.CheckChange = (edits, who) => _asked.Count < 2 ? Allow(edits, who) : Refuse(edits, who);

        await Assert.ThrowsAsync<RomEditRefusedException>(() => AnnSetsAsync(7, 8, 9));

        Assert.Equal(3, _asked.Count); // the two that were made and the one refused
        await AssertIsAsync([1, 5, 10], canUndo: true, canRedo: true);
        _session.CheckChange = null;
        await RedoAsync();
        await AssertIsAsync([2, 5, 10], canUndo: true, canRedo: true);
        await RedoAsync();
        await AssertIsAsync([3, 5, 10], canUndo: true, canRedo: false);
    }

    [Fact]
    public async Task ARomOpenedLater_IsAskedAboutToo_ButNotOneOpenedToCompareWith()
    {
        _session.CheckChange = Refuse; // before any ROM is open
        await OpenRomAsync();
        await UserSetsAsync(0, "1");
        AssertToldWhy();

        _sent.Clear();
        await OpenRomAsync("other.bin");
        await _session.RunAsync(new RomCommand("rom.openCompare", File: Path.Combine(_testRom.Folder, "test.bin")));
        Assert.Empty(_sent.OfType<RomErrorMessage>());
        Assert.Single(_asked);
        await UserSetsAsync(0, "1");
        AssertToldWhy();
        await AssertIsAsync([0], canUndo: false, canRedo: false);
    }

    [Fact]
    public void ACopyOfTheRom_IsntAskedAbout()
    {
        RomImage rom = _testRom.Open();
        rom.CheckChange = Refuse;

        SetCells(rom.CopyAsItIsNow(), [1]);

        Assert.Empty(_asked);
        Assert.Throws<RomEditRefusedException>(() => SetCells(rom, [1]));
    }
}
