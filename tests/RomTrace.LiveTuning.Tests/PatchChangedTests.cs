using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.LiveTuning.Tests;

/// <summary>
/// The patch in the open ROM can be made, taken out or changed while the ROM stays open.
/// </summary>
public sealed class PatchChangedTests : IDisposable
{
    private readonly LiveSetup setup = new();

    public void Dispose() => setup.Dispose();

    [Fact]
    public async Task APatchMadeInTheOpenRom_IsNoticed_AndSoIsUndoingAndRedoingIt()
    {
        await setup.OpenAsync(PatchedRom.WithoutPatch());
        Assert.Empty(setup.Tuner.State.Tables);

        await ChangeIntoAsync(PatchedRom.Make());
        Assert.Equal(PatchedRom.PatchNumber, setup.Tuner.State.PatchNumber);
        Assert.Contains(setup.Tuner.State.Tables, table => table.Name == PatchedRom.Timing);

        await setup.UndoAsync();
        Assert.Null(setup.Tuner.State.PatchNumber);
        Assert.Empty(setup.Tuner.State.Tables);

        await setup.RomSession.RunAsync(new RomCommand("rom.redo"));
        Assert.Equal(PatchedRom.PatchNumber, setup.Tuner.State.PatchNumber);
    }

    [Fact]
    public async Task AnotherPatch_StartsAgain_AsTheCarDoesntHaveThatOne()
    {
        await setup.OpenWithTheSameInTheCarAsync();
        setup.ReadAll();
        Assert.Equal("ask", setup.Tuner.State.Writing);

        await ChangeIntoAsync(PatchedRom.Make(patchNumber: 99));

        Assert.Equal(99u, setup.Tuner.State.PatchNumber);
        // What was read was about the old patch, so nothing is known until the car is read again.
        Assert.Equal("off", setup.Tuner.State.Writing);
        setup.ReadAll();
        Assert.Equal("off", setup.Tuner.State.Writing);
    }

    [Fact]
    public async Task ARecordDamagedByAnEdit_IsNoticed()
    {
        await setup.OpenWithTheSameInTheCarAsync();
        FoundPatchRecord found = PatchRecordFinder.Find(setup.Rom.ReadBytes(0, setup.Rom.Length));

        await setup.ChangeRomAsync((int)found.Address!.Value + 60, 0);

        Assert.Null(setup.Tuner.State.PatchNumber);
        Assert.NotEqual("", setup.Tuner.State.Problem);
    }

    [Fact]
    public async Task ChangingAValue_DoesntStartAgain()
    {
        await setup.OpenAndWriteAsync();

        await setup.ChangeRomAsync(PatchedRom.TimingAt, 41);

        Assert.Equal("on", setup.Tuner.State.Writing);
    }

    [Fact]
    public async Task ThePatch_CantBeChanged_WhileChangesGoToTheCar()
    {
        await setup.OpenAndWriteAsync();
        byte[] before = setup.Rom.ReadBytes(0, setup.Rom.Length);
        RomPatch patch = PatchRecordFinder.Find(before).Patch!;
        var places = new List<uint> { patch.RomSpace.Start, (uint)patch.RomSpace.End - 1 };
        foreach (ChangedPointer pointer in patch.Pointers)
        {
            places.Add(pointer.Address);
            places.Add(pointer.Address + 3);
        }

        foreach (uint place in places)
        {
            var ex = await Assert.ThrowsAsync<RomEditRefusedException>(() => setup.ChangeRomAsync((int)place, 0x12));
            Assert.Contains("Stop sending changes to the car first", ex.Message);
        }

        Assert.Equal(before, setup.Rom.ReadBytes(0, before.Length));
        Assert.Equal("on", setup.Tuner.State.Writing);
    }

    [Fact]
    public async Task UndoingThePatch_IsRefused_WhileChangesGoToTheCar()
    {
        await setup.OpenAsync(PatchedRom.WithoutPatch());
        await ChangeIntoAsync(PatchedRom.Make());
        setup.Car.Flash(PatchedRom.Make());
        setup.ReadAll();
        setup.TurnOnWriting();

        await setup.UndoAsync();

        Assert.Equal("on", setup.Tuner.State.Writing);
        Assert.Equal(PatchedRom.PatchNumber, setup.Tuner.State.PatchNumber);
        Assert.Equal(PatchedRom.Make(), setup.Rom.ReadBytes(0, setup.Rom.Length));
    }

    // Changes the open ROM into these bytes, as one change to undo, as making a patch does.
    private Task ChangeIntoAsync(byte[] wanted) =>
        setup.RomSession.EditOpenRomAsync(setup.RomSession.OpenRomNumber, changedBy: null, TimeSpan.FromSeconds(10), open =>
        {
            open.Rom.Apply([new ByteEdit(0, open.Rom.ReadBytes(0, wanted.Length), wanted)], "the patch");
            return new RomEdit<bool>(true);
        });
}
