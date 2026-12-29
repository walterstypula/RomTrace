using RomTrace.Definitions.Json;
using RomTrace.PatchMaker.Sh;
using RomTrace.PatchMaker.ShRunner;
using RomTrace.RomEditor;

namespace RomTrace.PatchMaker.Tests;

/// <summary>
/// The patch of the ROM that's open in the ROM editor.
/// </summary>
public sealed class OpenRomPatchTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("romtrace-openpatch-").FullName;
    private readonly RomSession romSession;
    private readonly OpenRomPatch patch;
    private RomImage rom = null!;
    private RomStateMessage romState = null!;
    private int looks;

    public OpenRomPatchTests()
    {
        File.WriteAllText(Path.Combine(folder, "definition.json"), MadeUpRom.Definition);
        romSession = new RomSession(() => folder, [new JsonDefinitionFormat()]);
        romSession.RomMayHaveChanged += (_, opened) => rom = opened;
        romSession.Send += message => romState = message as RomStateMessage ?? romState;
        patch = new OpenRomPatch(romSession, new RomPatcher(DataFolder, [new Sh2eProcessor()], [new Sh2eRunner()]));
        patch.Changed += () => Interlocked.Increment(ref looks);
        Directory.CreateDirectory(DataFolder);
        WriteDataFile(PatchDataText.Good);
    }

    private string DataFolder => Path.Combine(folder, "patch-data");

    public void Dispose() => TestFolder.Delete(folder);

    [Fact]
    public void BeforeARomIsOpened_ThereIsNothing()
    {
        Assert.Equal(0, patch.State.RomNumber);
        Assert.Equal("", patch.State.Problem);
        Assert.Empty(patch.State.Tables);
    }

    [Fact]
    public async Task OpeningARom_SaysWhatCanBePicked()
    {
        await OpenAsync(MadeUpRom.Make());

        PatchStateMessage state = patch.State;
        Assert.Equal("patchState", state.Type);
        Assert.Equal("", state.Problem);
        Assert.False(state.HasPatch);
        Assert.Equal(0xFFC - 16, state.RamFree); // from FFFF8004 to FFFF9000, less the marker
        Assert.Empty(state.Changes);
        Assert.NotEqual("", state.Checksums);
        Assert.Equal(MadeUpRom.All, state.Tables.Select(table => table.Name));
        Assert.Equal([16L, 16, 12, 4], state.Tables.Select(table => table.Bytes));
        Assert.Equal([true, true, false, false], state.Tables.Select(table => table.Picked));
        Assert.Equal([MadeUpRom.TimingB], state.Tables[0].GoesWith);
        Assert.Equal([MadeUpRom.Timing], state.Tables[1].GoesWith);
        Assert.Equal("Timing", state.Tables[0].Group);
        Assert.All(state.Tables, table => Assert.Equal("", table.Problem));
    }

    [Fact]
    public async Task MakeChangeAndTakeOut_EachIsOneStepToUndo()
    {
        await OpenAsync(MadeUpRom.Make());

        await patch.MakeAsync(MakeCommand(MadeUpRom.Fuel, MadeUpRom.Idle));
        await WaitForAsync(() => patch.State.HasPatch);
        byte[] patched = Bytes();
        Assert.Equal([false, false, true, true], patch.State.Tables.Select(table => table.Picked));
        Assert.Contains("\"Test Fuel\" is read from RAM at FFFF8014 (12 bytes).", patch.State.Changes);
        Assert.Contains("The start-up pointer at 1000 was 00002000 and is now 00008004.", patch.State.Changes);
        Assert.Contains("The block write function at 3000 was 55552FE6 and is now 5555D001.", patch.State.Changes);
        Assert.Contains("The pointer of \"Test Fuel\" at 1108 was 00004040 and is now 0000808C.", patch.State.Changes);
        Assert.Contains("flash it", romState.Status);
        Assert.Equal(1, rom.UndoSteps);
        Assert.Equal("the live tuning patch", rom.LastChange);

        await patch.TakeOutAsync(Command("patch.takeOut"));
        Assert.Equal(MadeUpRom.Make(), Bytes());
        Assert.Equal(2, rom.UndoSteps);

        await romSession.RunAsync(new RomCommand("rom.undo"));
        Assert.Equal(patched, Bytes());
        await romSession.RunAsync(new RomCommand("rom.undo"));
        Assert.Equal(MadeUpRom.Make(), Bytes());
        await WaitForAsync(() => !patch.State.HasPatch);
        await romSession.RunAsync(new RomCommand("rom.redo"));
        Assert.Equal(patched, Bytes());
        await WaitForAsync(() => patch.State.HasPatch);
    }

    [Fact]
    public async Task ARefusal_LeavesTheRomAndItsUndoAlone()
    {
        byte[] bytes = MadeUpRom.Make();
        bytes[0x9000] = 0; // the free ROM isn't free
        await OpenAsync(bytes);
        Assert.Contains("isn't free at 9000", patch.State.Problem);

        var ex = await Assert.ThrowsAsync<PatchRefusedException>(() => patch.MakeAsync(MakeCommand(MadeUpRom.Fuel)));

        Assert.Contains("isn't free at 9000", ex.Message);
        Assert.Equal(bytes, Bytes());
        Assert.Equal(0, rom.UndoSteps);
        await Assert.ThrowsAsync<PatchRefusedException>(() => patch.TakeOutAsync(Command("patch.takeOut")));
        Assert.Equal(0, rom.UndoSteps);
    }

    [Fact]
    public async Task ChecksumsWrongOnOpening_RefuseThePatch_UntilTheSavedFileIsOpened()
    {
        await OpenAsync(MakeWithWrongChecksums());
        Assert.Equal("RomTrace fixes the checksums when the ROM is saved.", patch.State.Checksums);
        string savedPath = Path.Combine(folder, "saved.bin");
        await romSession.RunAsync(new RomCommand("rom.saveAs", File: savedPath));
        await patch.LookAsync(Command("patch.look"));

        Assert.Contains("checksums were wrong when it was opened", patch.State.Problem);
        Assert.Equal("RomTrace fixes the checksums when the ROM is saved.", patch.State.Checksums);
        await Assert.ThrowsAsync<PatchRefusedException>(() => patch.MakeAsync(MakeCommand(MadeUpRom.Fuel)));

        await OpenAsync(File.ReadAllBytes(savedPath));
        Assert.Equal("", patch.State.Problem);
        await patch.MakeAsync(MakeCommand(MadeUpRom.Fuel));
    }

    // Gives the definition a checksum table with one entry, which covers the values at 5000 and
    // has a wrong number.
    private byte[] MakeWithWrongChecksums()
    {
        const string tables = "\"tables\": [";
        const string checksumTable = """
            { "type": "Switch", "name": "Checksum Fix", "storageAddress": "5200", "sizeY": 12,
              "states": [{ "name": "on", "data": "00 00 50 00 00 00 50 10 00 00 00 00" }] },
            """;
        int firstTableAt = MadeUpRom.Definition.IndexOf(tables, StringComparison.Ordinal) + tables.Length;
        File.WriteAllText(Path.Combine(folder, "definition.json"), MadeUpRom.Definition.Insert(firstTableAt, checksumTable));

        byte[] bytes = MadeUpRom.Make();
        MadeUpRom.Put(bytes, 0x5200, "00005000 00005010 00000000");
        return bytes;
    }

    [Fact]
    public async Task AnEditToTheChecksumTableFoundInTheRom_ChangesWhatIsSaidAboutTheChecksums()
    {
        const string memModel = "\"memModel\": \"SH7055\"";
        File.WriteAllText(Path.Combine(folder, "definition.json"),
            MadeUpRom.Definition.Replace(memModel, memModel + ", \"checksumModule\": \"subarudbw\""));
        byte[] bytes = MadeUpRom.Make();
        // Two checksums, each of 4 bytes of 55: 55555555 + 05505005 is the 5AA5A55A it has to be.
        MadeUpRom.Put(bytes, 0x5200, "00005300 00005304 05505005 00005304 00005308 05505005");
        await OpenAsync(bytes);
        Assert.Equal("RomTrace fixes the checksums when the ROM is saved.", patch.State.Checksums);

        // The end of the first range.
        var edit = new ByteEdit(0x5204, [0x00, 0x00, 0x53, 0x04], [0x00, 0x00, 0x53, 0x08]);
        await romSession.EditOpenRomAsync(romSession.OpenRomNumber, null, TimeSpan.FromSeconds(10), open =>
        {
            open.Rom.Apply([edit], "a made-up edit");
            return new RomEdit<bool>(true);
        });
        await patch.LookAsync(Command("patch.look"));

        Assert.Contains("An edit changed the checksum table", patch.State.Checksums);
        Assert.Equal(rom.CheckChecksums().Text, patch.State.Checksums);
    }

    [Fact]
    public async Task WhenOtherCodeDoesntAllowTheChange_NothingIsChanged()
    {
        await OpenAsync(MadeUpRom.Make());
        romSession.CheckChange = (_, _) => "Not while it's on.";

        var ex = await Assert.ThrowsAsync<RomEditRefusedException>(() => patch.MakeAsync(MakeCommand(MadeUpRom.Fuel)));

        Assert.Equal("Not while it's on.", ex.Message);
        Assert.Equal(MadeUpRom.Make(), Bytes());
    }

    [Fact]
    public async Task ACommandForAnotherRom_IsRefused()
    {
        await OpenAsync(MadeUpRom.Make());
        int old = romSession.OpenRomNumber;
        await OpenAsync(MadeUpRom.Make());

        await Assert.ThrowsAsync<RomEditRefusedException>(() => patch.MakeAsync(new PatchCommand("patch.make", old, [MadeUpRom.Fuel])));
        await Assert.ThrowsAsync<RomEditRefusedException>(() => patch.TakeOutAsync(new PatchCommand("patch.takeOut", old)));
        await Assert.ThrowsAsync<RomEditRefusedException>(() => patch.LookAsync(new PatchCommand("patch.look", old)));
        await Assert.ThrowsAsync<PatchRefusedException>(() => patch.MakeAsync(new PatchCommand("patch.make", null, [MadeUpRom.Fuel])));
        await Assert.ThrowsAsync<PatchRefusedException>(() => patch.MakeAsync(Command("patch.make")));
        Assert.Equal(MadeUpRom.Make(), Bytes());
    }

    [Fact]
    public async Task WithoutADataFile_NothingCanBeMade_ButAPatchCanBeTakenOut()
    {
        await OpenAsync(MadeUpRom.Make());
        await patch.MakeAsync(MakeCommand(MadeUpRom.Fuel));
        File.Delete(Path.Combine(DataFolder, "MADEUP01.json"));

        await patch.LookAsync(Command("patch.look"));

        Assert.Contains("doesn't know this ROM's ECU", patch.State.Problem);
        Assert.True(patch.State.HasPatch);
        Assert.Empty(patch.State.Tables);
        Assert.Contains(patch.State.Changes, change => change.StartsWith("\"Test Fuel\"")); // from the definition
        await Assert.ThrowsAsync<PatchRefusedException>(() => patch.MakeAsync(MakeCommand(MadeUpRom.Fuel)));

        await patch.TakeOutAsync(Command("patch.takeOut"));
        Assert.Equal(MadeUpRom.Make(), Bytes());
    }

    [Fact]
    public async Task Look_ReadsTheDataFileAgain()
    {
        WriteDataFile("{");
        await OpenAsync(MadeUpRom.Make());
        Assert.Contains("\"MADEUP01.json\" can't be used", patch.State.Problem);

        WriteDataFile(PatchDataText.Good);
        await patch.LookAsync(Command("patch.look"));

        Assert.Equal("", patch.State.Problem);
    }

    [Fact]
    public async Task WhatStillHasToBeChecked_IsInTheState_ForAsLongAsTheFileSaysIt()
    {
        WriteDataFile(PatchDataText.Good.Replace("\"formatVersion\": 1,", "\"formatVersion\": 1, \"toCheck\": [\"The free RAM.\"],"));
        await OpenAsync(MadeUpRom.Make());
        Assert.Equal(["The free RAM."], patch.State.ToCheck);
        Assert.Equal("", patch.State.Problem); // the patch can be made all the same

        WriteDataFile(PatchDataText.Good);
        await patch.LookAsync(Command("patch.look"));
        Assert.Empty(patch.State.ToCheck);
    }

    // Looking asks for the open ROM, which says that it may have changed, which is a reason to look.
    [Fact]
    public async Task LookingAtTheRom_IsntAReasonToLookAgain()
    {
        await OpenAsync(MadeUpRom.Make());
        await patch.LookAsync(Command("patch.look"));
        await patch.LookAsync(Command("patch.look"));
        Assert.Equal(3, looks);

        await romSession.EditOpenRomAsync(romSession.OpenRomNumber, null, TimeSpan.FromSeconds(10), _ => new RomEdit<int>(0));
        await patch.LookAsync(Command("patch.look"));
        Assert.Equal(4, looks);
    }

    private PatchCommand Command(string type) => new(type, romSession.OpenRomNumber);

    private PatchCommand MakeCommand(params string[] tables) => new("patch.make", romSession.OpenRomNumber, tables);

    private byte[] Bytes() => rom.ReadBytes(0, rom.Length);

    private void WriteDataFile(string text) => File.WriteAllText(Path.Combine(DataFolder, "MADEUP01.json"), text);

    private async Task OpenAsync(byte[] bytes)
    {
        string path = Path.Combine(folder, $"test{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(path, bytes);
        int before = romSession.OpenRomNumber;
        await romSession.RunAsync(new RomCommand("rom.open", File: path));
        Assert.NotEqual(before, romSession.OpenRomNumber);
        await WaitForAsync(() => patch.State.RomNumber == romSession.OpenRomNumber && Volatile.Read(ref looks) > 0);
    }

    // The ROM is looked at on another thread.
    private static async Task WaitForAsync(Func<bool> happened)
    {
        DateTime giveUp = DateTime.UtcNow.AddSeconds(20);
        while (!happened())
        {
            Assert.True(DateTime.UtcNow < giveUp, "It never happened.");
            await Task.Delay(10);
        }
    }
}
