using RomTrace.Definitions.Json;
using RomTrace.PatchMaker;
using RomTrace.PatchMaker.Sh;
using RomTrace.PatchMaker.ShRunner;
using RomTrace.PatchMaker.Tests;
using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.PatchDataFinder.Tests;

/// <summary>
/// Drafting from the open ROM, a made-up one. Most tests change one thing in the ROM first.
/// </summary>
public sealed class OpenRomDraftTests : IDisposable
{
    // Each test gets an empty folder of its own.
    private readonly string folder = Directory.CreateTempSubdirectory("PatchDataFinderTests").FullName;
    private readonly string romPath;
    private readonly string draftFolder;
    private readonly byte[] rom = MadeUpRom.Build();
    private readonly RomSession session;
    private readonly OpenRomDraft drafter;

    private RomImage openRom = null!;
    private PatchDraftResultMessage result = null!; // the answer to the last one asked for

    public OpenRomDraftTests()
    {
        romPath = Path.Combine(folder, "rom.bin");
        draftFolder = Path.Combine(folder, "new", "patch-data");
        WriteDefinition(MadeUpRom.Definition());
        session = new RomSession(() => folder, [new JsonDefinitionFormat()]);
        session.RomMayHaveChanged += (_, opened) => openRom = opened;
        drafter = new OpenRomDraft(session, draftFolder);
    }

    public void Dispose() => TestFolder.Delete(folder);

    private string DraftPath => Path.Combine(draftFolder, MadeUpRom.InternalId + ".json");

    private void WriteDefinition(string text) => File.WriteAllText(Path.Combine(folder, "definition.json"), text);

    private async Task OpenAsync()
    {
        File.WriteAllBytes(romPath, rom);
        int before = session.OpenRomNumber;
        await session.RunAsync(new RomCommand("rom.open", File: romPath));
        Assert.NotEqual(before, session.OpenRomNumber);
    }

    private async Task MakeAsync() =>
        result = await drafter.MakeAsync(Command("patchDraft.make") with { RomId = MadeUpRom.RomId });

    private PatchDraftCommand Command(string type) => new(type, session.OpenRomNumber);

    private PatchData RunAndReadDraft()
    {
        Task.Run(OpenAsync).GetAwaiter().GetResult();
        Task.Run(MakeAsync).GetAwaiter().GetResult();
        Assert.Equal("", result.Problem);
        Assert.Empty(result.Missing);
        Assert.Equal(DraftPath, result.File);
        return ReadDraft();
    }

    private PatchData ReadDraft() => PatchDataReader.Read(draftFolder, MadeUpRom.InternalId);

    private void AssertNothingWritten(string reason)
    {
        Task.Run(OpenAsync).GetAwaiter().GetResult();
        Task.Run(MakeAsync).GetAwaiter().GetResult();
        AssertRefused(reason);
    }

    private void AssertRefused(string reason)
    {
        Assert.NotEqual("", result.Problem);
        Assert.Contains(reason, string.Join("\n", [result.Problem, .. result.Missing]));
        Assert.Equal("", result.File);
        Assert.False(File.Exists(DraftPath));
    }

    [Fact]
    public void TheDraft_HasTheTwoFunctions()
    {
        PatchData draft = RunAndReadDraft();

        Assert.Equal(new ExpectedPointer(MadeUpRom.StartUpPointerAt, MadeUpRom.StartUpFunctionAt), draft.StartUpPointer);
        Assert.Equal((uint)MadeUpRom.BlockWriteAt, draft.BlockWrite.Address);
        Assert.Equal("E3002FE62FD62FC62FB6", Convert.ToHexString(draft.BlockWrite.Holds));
    }

    [Fact]
    public void TheDraft_HasTheTablesItKnows_AndNoFuelCut()
    {
        PatchData draft = RunAndReadDraft();

        Assert.Equal(
            ["Base Timing", "MAF Sensor Scaling", "Injector Flow Scaling", "Primary Open Loop Fueling", "Primary Open Loop Fueling (Failsafe)"],
            draft.Tables.Select(table => table.Name));
        AssertPointer(draft.Tables[0], MadeUpRom.TimingPointerAt, MadeUpRom.TimingDescriptionAt, TablePointerKind.TwoAxis);
        AssertPointer(draft.Tables[1], MadeUpRom.MafPointerAt, MadeUpRom.MafDescriptionAt, TablePointerKind.OneAxis);
        AssertPointer(draft.Tables[2], MadeUpRom.InjectorFlowPointerAt, MadeUpRom.InjectorFlowAt, TablePointerKind.Value);
        Assert.Equal(["Primary Open Loop Fueling (Failsafe)"], draft.Tables[3].GoesWith);
        Assert.DoesNotContain(result.Tables.Concat(result.LeftOut), line => line.Contains("Fuel Cut"));
    }

    private static void AssertPointer(PatchableTable table, int address, int holds, TablePointerKind kind) =>
        Assert.Equal([new TablePointer((uint)address, (uint)holds, kind)], table.Pointers);

    // The start-up function clears FFFF6000 to FFFF7FFF, and the program holds the addresses
    // FFFF6000, FFFF7000 and FFFF7100. So the longest stretch is 6001 to 6FFF, and its last half is taken.
    [Fact]
    public void TheFreeRam_IsCleared_AndAwayFromWhatTheProgramUses()
    {
        Assert.Equal(new MemoryRange(0xFFFF6810, 0x7F0), RunAndReadDraft().FreeRam);
    }

    [Fact]
    public void TheFreeRam_StaysAwayFromTheStack()
    {
        MadeUpRom.WriteNumber(rom, MadeUpRom.StackAddressAt, unchecked((int)0xFFFF6C00));

        Assert.Equal(0xFFFF6800, RunAndReadDraft().FreeRam.End);
    }

    [Fact]
    public void WithoutTheStacksAddress_NothingIsWritten()
    {
        MadeUpRom.WriteHex(rom, MadeUpRom.StackAddressAt, "FFFFFFFF");
        AssertNothingWritten("where the stack starts");
    }

    // Only an address from FFFF8000 on can be kept in 2 bytes, so this clears FFFF9000 to FFFFAFFF.
    [Fact]
    public void TheFreeRam_IsAwayFromAnAddressKeptIn2Bytes()
    {
        MadeUpRom.WriteNumber(rom, MadeUpRom.StartUpFunctionAt + 0x24, unchecked((int)0xFFFF9000));
        Assert.Equal(new MemoryRange(0xFFFFA010, 0xFF0), RunAndReadDraft().FreeRam);
        File.Delete(DraftPath);

        MadeUpRom.WriteHex(rom, MadeUpRom.StartUpFunctionAt + 0xC0, "9100" + "0009" + "A800"); // mov.w @(the A800),R1

        Assert.Equal(new MemoryRange(0xFFFF9C10, 0xBF0), RunAndReadDraft().FreeRam);
    }

    [Fact]
    public void ANumberFarFromAnyFunction_IsntTakenForAnAddress()
    {
        MadeUpRom.WriteNumber(rom, MadeUpRom.StartUpFunctionAt + 0x24, unchecked((int)0xFFFF9000));

        MadeUpRom.WriteHex(rom, 0xF000, "9100" + "0009" + "A800");

        Assert.Equal(new MemoryRange(0xFFFFA010, 0xFF0), RunAndReadDraft().FreeRam);
    }

    [Fact]
    public void HalfOfANumberTheProgramLoads_IsntTakenForAnInstruction()
    {
        MadeUpRom.WriteNumber(rom, MadeUpRom.StartUpFunctionAt + 0x24, unchecked((int)0xFFFF9000));

        // mov.l @(the 00049100),R1: its second half looks like an instruction that loads the A800.
        MadeUpRom.WriteHex(rom, MadeUpRom.StartUpFunctionAt + 0xC0,
            "D100" + "0009" + "00049100" + "0009" + "A800");

        Assert.Equal(new MemoryRange(0xFFFFA010, 0xFF0), RunAndReadDraft().FreeRam);
    }

    [Fact]
    public void HalfOfANumber_DoesntHideAnAddressInUse()
    {
        MadeUpRom.WriteNumber(rom, MadeUpRom.StartUpFunctionAt + 0x24, unchecked((int)0xFFFF9000));

        // mov.l @(the 0000D100),R1: its second half looks like an instruction that loads the 4 bytes
        // after it. Those are a real one, mov.w @(the A800),R1.
        MadeUpRom.WriteHex(rom, MadeUpRom.StartUpFunctionAt + 0xC0,
            "D100" + "0009" + "0000D100" + "9100" + "0009" + "A800");

        Assert.Equal(new MemoryRange(0xFFFF9C10, 0xBF0), RunAndReadDraft().FreeRam);
    }

    [Fact]
    public void TheFreeRom_IsEmpty()
    {
        Assert.Equal(new MemoryRange(0x6000, 0x8000), RunAndReadDraft().FreeRom);
    }

    // What the draft is for: RomTrace makes a patch with it, and runs its own checks on it.
    [Fact]
    public async Task APatch_CanBeMadeFromTheDraft()
    {
        PatchData draft = RunAndReadDraft();
        string[] tables = draft.Tables.Select(table => table.Name).ToArray();
        var patch = new OpenRomPatch(session, new RomPatcher(draftFolder, [new Sh2eProcessor()], [new Sh2eRunner()]));

        await patch.MakeAsync(new PatchCommand("patch.make", session.OpenRomNumber, tables));
        await patch.LookAsync(new PatchCommand("patch.look", session.OpenRomNumber));

        Assert.Equal("", patch.State.Problem);
        Assert.True(patch.State.HasPatch);
        Assert.All(patch.State.Tables, table => Assert.Equal("", table.Problem));
        Assert.All(patch.State.Tables, table => Assert.True(table.Picked));
    }

    [Fact]
    public void EveryPointerToATable_IsInTheDraft()
    {
        MadeUpRom.WriteNumber(rom, MadeUpRom.SpareAt, MadeUpRom.TimingDescriptionAt);

        Assert.Equal(
            [(uint)MadeUpRom.TimingPointerAt, (uint)MadeUpRom.SpareAt],
            RunAndReadDraft().Tables[0].Pointers.Select(pointer => pointer.Address));
    }

    [Fact]
    public void ATable_TheProgramAlsoUsesInAnotherWay_IsLeftOut()
    {
        MadeUpRom.WriteNumber(rom, MadeUpRom.SpareAt, MadeUpRom.TimingAt);

        AssertLeftOut("Base Timing", "its address is also somewhere that isn't a description of it.");
    }

    [Fact]
    public void ATable_WithAnotherSizeInTheRom_IsLeftOut()
    {
        MadeUpRom.WriteNumber(rom, MadeUpRom.TimingDescriptionAt, (6 << 16) + 3);

        AssertLeftOut("Base Timing", "the program has no description of it with the definition's size.");
    }

    [Fact]
    public void ATable_NothingPointsTo_IsLeftOut()
    {
        MadeUpRom.WriteNumber(rom, MadeUpRom.TimingPointerAt, 0);

        AssertLeftOut("Base Timing", "nothing in the program points to it.");
    }

    [Fact]
    public void ATable_WithTooManyPointers_IsLeftOut()
    {
        for (int i = 0; i < 16; i++)
        {
            MadeUpRom.WriteNumber(rom, MadeUpRom.SpareAt + i * 4, MadeUpRom.TimingDescriptionAt);
        }

        AssertLeftOut("Base Timing", "17 places look like pointers to it, more than the 16 a patch can change.");
    }

    [Fact]
    public void ATable_ThatSharesItsValues_IsLeftOut()
    {
        WriteDefinition(MadeUpRom.Definition().Replace($"\"{MadeUpRom.FailsafeAt:X}\"", $"\"{MadeUpRom.FuelingAt:X}\""));

        AssertLeftOut("Primary Open Loop Fueling (Failsafe)", "it shares its values with Primary Open Loop Fueling.");
        Assert.DoesNotContain(ReadDraft().ToCheck, check => check.Contains("it isn't picked"));
    }

    private void AssertLeftOut(string name, string reason)
    {
        Assert.DoesNotContain(RunAndReadDraft().Tables, table => table.Name == name);
        Assert.Contains($"{name}: {reason}", result.LeftOut);
    }

    [Fact]
    public void ATable_WithoutTheOneThatGoesWithIt_IsSomethingToCheck()
    {
        MadeUpRom.WriteNumber(rom, MadeUpRom.FailsafePointerAt, 0);

        AssertNotPicked("Primary Open Loop Fueling", partner: "Primary Open Loop Fueling (Failsafe)");
    }

    [Fact]
    public void TheOtherWayRound_ItIsSomethingToCheckToo()
    {
        MadeUpRom.WriteNumber(rom, MadeUpRom.FuelingPointerAt, 0);

        AssertNotPicked("Primary Open Loop Fueling (Failsafe)", partner: "Primary Open Loop Fueling");
    }

    private void AssertNotPicked(string name, string partner)
    {
        PatchData draft = RunAndReadDraft();
        PatchableTable table = draft.Tables.Single(table => table.Name == name);
        Assert.False(table.Picked);
        Assert.Empty(table.GoesWith);
        Assert.Contains(draft.ToCheck, check => check.StartsWith($"{name}: it isn't picked, as the table that goes with it, {partner}, isn't in the draft."));
    }

    // The user picks fewer when making the patch.
    [Fact]
    public void TablesThatNeedMoreThanTheFreeRam_AreStillDrafted_AndPicked()
    {
        MakeMafTableLong(1000);

        PatchData draft = RunAndReadDraft();

        Assert.True(draft.Tables.Sum(table => table.Length) > draft.FreeRam.Length);
        Assert.All(draft.Tables, table => Assert.True(table.Picked));
    }

    // None is unticked for the user, so the patch waits until they do.
    [Fact]
    public async Task APatchWithTablesThatDontFit_IsRefused_UntilSomeAreUnticked()
    {
        MakeMafTableLong(1000);
        PatchData draft = RunAndReadDraft();
        var patch = new OpenRomPatch(session, new RomPatcher(draftFolder, [new Sh2eProcessor()], [new Sh2eRunner()]));
        string[] all = draft.Tables.Select(table => table.Name).ToArray();

        await patch.LookAsync(new PatchCommand("patch.look", session.OpenRomNumber));
        Assert.True(patch.State.Tables.Where(table => table.Picked).Sum(table => table.Bytes) > patch.State.RamFree);
        var ex = await Assert.ThrowsAsync<PatchRefusedException>(
            () => patch.MakeAsync(new PatchCommand("patch.make", session.OpenRomNumber, all)));

        Assert.Contains("enough free RAM", ex.Message);
        Assert.Equal(rom, openRom.ReadBytes(0, openRom.Length));

        string[] fewer = all.Where(name => name != "MAF Sensor Scaling").ToArray();
        await patch.MakeAsync(new PatchCommand("patch.make", session.OpenRomNumber, fewer));
        await patch.LookAsync(new PatchCommand("patch.look", session.OpenRomNumber));
        Assert.True(patch.State.HasPatch);
    }

    [Fact]
    public void ADraftRomTraceRefuses_IsntLeftBehind()
    {
        MakeMafTableLong(1025);

        AssertNothingWritten("1024");
    }

    private void MakeMafTableLong(int cells)
    {
        const int newMafAt = 0xE000; // there's room for a long one there
        WriteDefinition(MadeUpRom.Definition()
            .Replace("\"sizeY\": 6", $"\"sizeY\": {cells}")
            .Replace($"\"{MadeUpRom.MafAt:X}\"", $"\"{newMafAt:X}\""));
        MadeUpRom.WriteNumber(rom, MadeUpRom.MafDescriptionAt, cells << 16);
        MadeUpRom.WriteNumber(rom, MadeUpRom.MafDescriptionAt + 8, newMafAt);
    }

    [Fact]
    public void ARomId_ThatIsntInTheRom_IsSomethingToCheck()
    {
        MadeUpRom.WriteHex(rom, MadeUpRom.RomIdAt, "0000000000");

        Assert.Contains(RunAndReadDraft().ToCheck, check => check.StartsWith($"ROM ID {MadeUpRom.RomId}:") && check.Contains("It isn't in this ROM"));
    }

    [Fact]
    public void WithSeveralThingsMissing_EachIsSaid()
    {
        rom[MadeUpRom.StartUpFunctionAt] = 0;
        rom[MadeUpRom.BlockWriteAt] = 0;
        rom.AsSpan(0x10, 0x1000).Fill(0x40);
        rom.AsSpan(0x6000).Fill(0x40);
        rom.AsSpan(MadeUpRom.TimingPointerAt, MadeUpRom.StartUpPointerAt - MadeUpRom.TimingPointerAt).Clear();

        AssertNothingWritten("No draft was made");

        Assert.Equal(4, result.Missing.Count);
        Assert.Contains(result.Missing, line => line.Contains("clears the RAM at start-up"));
        Assert.Contains(result.Missing, line => line.Contains("writes a block to RAM"));
        Assert.Contains(result.Missing, line => line.Contains("free ROM"));
        Assert.Contains(result.Missing, line => line.Contains("any table"));
    }

    [Fact]
    public void WithoutTheStartUpFunction_NothingIsWritten()
    {
        rom[MadeUpRom.StartUpFunctionAt] = 0;
        AssertNothingWritten("the function that clears the RAM at start-up");
    }

    [Fact]
    public void WithTwoPointersToTheStartUpFunction_NothingIsWritten()
    {
        MadeUpRom.WriteNumber(rom, MadeUpRom.SpareAt, MadeUpRom.StartUpFunctionAt);
        AssertNothingWritten("the function that clears the RAM at start-up");
    }

    [Fact]
    public void WithTwoBlockWriteFunctions_NothingIsWritten()
    {
        rom.AsSpan(MadeUpRom.BlockWriteAt, 0x40).CopyTo(rom.AsSpan(MadeUpRom.BlockWriteAt + 0x100));
        AssertNothingWritten("the function that writes a block to RAM over SSM");
    }

    [Fact]
    public void WithoutEnoughClearedRam_NothingIsWritten()
    {
        MadeUpRom.WriteNumber(rom, MadeUpRom.StartUpFunctionAt + 0x28, 0x40); // how many times it clears 4 bytes
        AssertNothingWritten("free RAM");
    }

    [Fact]
    public void WithoutEmptyRom_NothingIsWritten()
    {
        rom.AsSpan(0x10, 0x1000).Fill(0x40);
        rom.AsSpan(0x6000).Fill(0x40);
        AssertNothingWritten("free ROM");
    }

    [Fact]
    public void WithNoneOfItsTables_NothingIsWritten()
    {
        rom.AsSpan(MadeUpRom.TimingPointerAt, MadeUpRom.StartUpPointerAt - MadeUpRom.TimingPointerAt).Clear();
        AssertNothingWritten("any table that can be tuned live");
    }

    [Fact]
    public void ARomOfA16BitEcu_IsRefused()
    {
        WriteDefinition(MadeUpRom.Definition(memModel: "68HC16Y5"));
        AssertNothingWritten("32-bit");
    }

    [Fact]
    public void ARomWithAPatch_IsRefused()
    {
        PutPatchInRom();
        AssertNothingWritten("live tuning patch in it");
    }

    private void PutPatchInRom()
    {
        var patch = new RomPatch(MadeUpRom.RomId, PatchNumber: 1, new MemoryRange(0xFFFF6800, 0x100), new MemoryRange(0x8000, 0x100), Tables: [], Pointers: []);
        PatchRecordWriter.Write(patch).CopyTo(rom, 0x8000);
    }

    [Fact]
    public void ARomWithWrongChecksums_IsRefused()
    {
        MakeChecksumsWrong();
        AssertNothingWritten("checksums were wrong");
    }

    [Fact]
    public async Task ARomWithWrongChecksums_IsStillRefused_AfterItsSaved()
    {
        MakeChecksumsWrong();
        await OpenAsync();
        string savedPath = Path.Combine(folder, "saved.bin");
        await session.RunAsync(new RomCommand("rom.saveAs", File: savedPath));
        Assert.True(File.Exists(savedPath));

        await MakeAsync();

        AssertRefused("checksums were wrong");
    }

    // A checksum table with one entry, which covers the values at 3000 and has a wrong number.
    private void MakeChecksumsWrong()
    {
        const int checksumsAt = 0x3180;
        MadeUpRom.WriteHex(rom, checksumsAt, "00003000" + "00003010" + "00000000");
        WriteDefinition(MadeUpRom.Definition().Replace("\"tables\": [", $$"""
            "tables": [
              { "type": "Switch", "name": "Checksum Fix", "storageAddress": "{{checksumsAt:X}}", "sizeY": 12,
                "states": [{ "name": "on", "data": "00 00 30 00 00 00 30 10 00 00 00 00" }] },
            """));
    }

    [Theory]
    [InlineData("mine")]
    [InlineData("{}")]
    public async Task ItNeverWritesOverAFile(string text)
    {
        WriteDataFile(text);
        await OpenAsync();

        PatchDraftOfferMessage offer = await drafter.LookAsync(Command("patchDraft.look"), carRomId: null);
        await MakeAsync();

        Assert.False(offer.CanDraft);
        Assert.Equal("", offer.WhyNot); // looking for the patch says what's wrong with the file
        Assert.Contains(DraftPath, result.Problem);
        Assert.Equal("", result.File);
        Assert.Equal(text, File.ReadAllText(DraftPath));
    }

    private void WriteDataFile(string text)
    {
        Directory.CreateDirectory(draftFolder);
        File.WriteAllText(DraftPath, text);
    }

    [Fact]
    public async Task AFileThatComesWhileItLooks_IsntWrittenOver()
    {
        await OpenAsync();
        AfterTheCopy(() => WriteDataFile("mine"));

        await MakeAsync();

        Assert.Contains(DraftPath, result.Problem);
        Assert.Equal("mine", File.ReadAllText(DraftPath));
    }

    [Fact]
    public async Task ItNeverChangesTheRom()
    {
        await OpenAsync();
        await MakeAsync();

        Assert.Equal(MadeUpRom.Build(), openRom.ReadBytes(0, openRom.Length));
        Assert.Equal(0, openRom.UndoSteps);
        Assert.Equal(MadeUpRom.Build(), File.ReadAllBytes(romPath));
    }

    [Fact]
    public async Task TheRomEditedWhileItLooks_MeansNoFile()
    {
        await OpenAsync();
        Task editing = Task.CompletedTask;
        AfterTheCopy(() => editing = session.EditOpenRomAsync(session.OpenRomNumber, changedBy: null, TimeSpan.FromSeconds(20), open =>
        {
            open.Rom.Apply([new ByteEdit(MadeUpRom.TimingAt, open.Rom.ReadBytes(MadeUpRom.TimingAt, 1), [0x41])], "a test");
            return new RomEdit<bool>(true);
        }));

        await MakeAsync();

        await editing;
        AssertRefused("The ROM was changed while");
        AssertRefused("Try again");
    }

    [Fact]
    public async Task AnotherRomOpenedWhileItLooks_MeansNoFile()
    {
        await OpenAsync();
        Task opening = Task.CompletedTask;
        AfterTheCopy(() => opening = session.RunAsync(new RomCommand("rom.open", File: romPath)));

        await MakeAsync();

        await opening;
        AssertRefused("isn't open in RomTrace any more");
        AssertRefused("Try again");
    }

    // Runs this just after the ROM was copied. The ROM is still held then, so what's asked of the
    // editor here comes first when it's free again, before the file is written.
    private void AfterTheCopy(Action run)
    {
        bool hasRun = false;
        session.RomMayHaveChanged += (_, _) =>
        {
            if (!hasRun)
            {
                hasRun = true;
                run();
            }
        };
    }

    // As from two pages.
    [Fact]
    public async Task TwoDraftsAtOnce_WriteOneFile_AndBothAreAnswered()
    {
        await OpenAsync();
        PatchDraftCommand command = Command("patchDraft.make") with { RomId = MadeUpRom.RomId };

        PatchDraftResultMessage[] results = await Task.WhenAll(drafter.MakeAsync(command), drafter.MakeAsync(command));

        PatchDraftResultMessage made = Assert.Single(results, answer => answer.File != "");
        PatchDraftResultMessage refused = Assert.Single(results, answer => answer.File == "");
        Assert.Equal(DraftPath, made.File);
        Assert.Contains("There's already a file", refused.Problem);
        Assert.NotEmpty(ReadDraft().ToCheck);
        Assert.Equal([DraftPath], Directory.GetFiles(draftFolder));
    }

    [Fact]
    public async Task AFolderThatCantBeMade_IsSaid()
    {
        File.WriteAllText(Path.Combine(folder, "new"), "a file where the folder should be");
        await OpenAsync();

        await MakeAsync();

        AssertRefused("The draft couldn't be saved.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("01020304")]
    [InlineData("010203040G")]
    [InlineData("0102030405 06")]
    public async Task WithoutARomIdOf10HexDigits_NothingIsWritten(string? romId)
    {
        await OpenAsync();

        result = await drafter.MakeAsync(Command("patchDraft.make") with { RomId = romId });

        AssertRefused("10 hex digits");
    }

    [Fact]
    public async Task ARomIdInSmallLettersWithSpacesAround_IsTaken()
    {
        await OpenAsync();

        result = await drafter.MakeAsync(Command("patchDraft.make") with { RomId = " 0a0b0c0d0e " });

        Assert.Equal("0A0B0C0D0E", ReadDraft().RomId);
    }

    [Fact]
    public async Task ACommandWithoutARom_OrForAnotherOne_IsAnsweredToo()
    {
        await OpenAsync();

        result = await drafter.MakeAsync(new PatchDraftCommand("patchDraft.make", RomId: MadeUpRom.RomId));
        Assert.Equal(0, result.RomNumber);
        AssertRefused("which ROM");

        result = await drafter.MakeAsync(new PatchDraftCommand("patchDraft.make", 7, MadeUpRom.RomId));
        Assert.Equal(7, result.RomNumber);
        AssertRefused("isn't open in RomTrace any more");
    }

    // Each a reason not to draft that's the user's to know about, so it isn't only refused later.
    [Theory]
    [InlineData("16-bit", "32-bit")]
    [InlineData("patched", "live tuning patch in it")]
    [InlineData("checksums", "checksums were wrong")]
    public async Task ARomThatCantBeDrafted_IsntOffered(string whatsWrong, string reason)
    {
        if (whatsWrong == "16-bit")
        {
            WriteDefinition(MadeUpRom.Definition(memModel: "68HC16Y5"));
        }
        else if (whatsWrong == "patched")
        {
            // One byte of its record is wrong, so it's a damaged patch, which counts too.
            PutPatchInRom();
            rom[0x8000 + 20] ^= 1;
            Assert.Equal(PatchRecordStatus.Damaged, PatchRecordFinder.Find(rom).Status);
        }
        else
        {
            MakeChecksumsWrong();
        }
        await OpenAsync();

        PatchDraftOfferMessage offer = await drafter.LookAsync(Command("patchDraft.look"), carRomId: null);

        Assert.False(offer.CanDraft);
        Assert.Contains(reason, offer.WhyNot);
    }

    [Fact]
    public async Task ARomWhoseIdCantBeAFileName_IsntOffered_AndNothingIsWritten()
    {
        // Windows keeps the name CON for itself.
        rom.AsSpan(MadeUpRom.IdTextAt, 3).Clear();
        "CON"u8.CopyTo(rom.AsSpan(MadeUpRom.IdTextAt));
        WriteDefinition(MadeUpRom.Definition().Replace($"\"internalIdString\": \"{MadeUpRom.InternalId}\"", "\"internalIdString\": \"CON\""));
        await OpenAsync();

        PatchDraftOfferMessage offer = await drafter.LookAsync(Command("patchDraft.look"), carRomId: null);
        await MakeAsync();

        Assert.False(offer.CanDraft);
        Assert.Equal("", offer.WhyNot);
        AssertRefused("keeps for itself");
        Assert.False(Directory.Exists(draftFolder));
    }

    // The definition's own is 0102030405.
    [Theory]
    [InlineData("0102030405", null, "0102030405", "From the ROM's definition.")]
    [InlineData(" 0a02030405 ", null, "0A02030405", "From the ROM's definition.")]
    [InlineData("", "0A02030405", "0A02030405", "From the connected car.")]
    [InlineData("not one", "0A02030405", "0A02030405", "From the connected car.")]
    [InlineData("0a02030405", "0A02030405", "0A02030405", "The ROM's definition has the same one.")]
    [InlineData("0102030405", "0A02030405", "", "The connected car gives 0A02030405, but the ROM's definition says 0102030405.")]
    [InlineData("", null, "", "Type the ROM ID")]
    [InlineData("01020304", "01020304", "", "Type the ROM ID")]
    public async Task TheRomId_IsFilledInFromTheCarOrTheDefinition_UnlessTheyDisagree(string inDefinition, string? inCar, string filledIn, string text)
    {
        WriteDefinition(MadeUpRom.Definition().Replace($"\"ecuId\": \"{MadeUpRom.RomId}\"", $"\"ecuId\": \"{inDefinition}\""));
        await OpenAsync();

        PatchDraftOfferMessage offer = await drafter.LookAsync(Command("patchDraft.look"), inCar);

        Assert.True(offer.CanDraft);
        Assert.Equal("", offer.WhyNot);
        Assert.Equal(session.OpenRomNumber, offer.RomNumber);
        Assert.Equal(filledIn, offer.RomId);
        Assert.Contains(text, offer.RomIdText);
    }

    // That's the ROM ID of another car.
    [Fact]
    public async Task TheRomIdOfABase_IsntUsed()
    {
        WriteDefinition(MadeUpRom.Definition()
            .Replace($"\"ecuId\": \"{MadeUpRom.RomId}\", ", "")
            .Replace("\"roms\": [", """
                "roms": [
                  { "romId": { "xmlId": "MADEBASE", "ecuId": "0A0B0C0D0E" }, "tables": [] },
                """)
            .Replace("\"romId\": { \"xmlId\": \"MADEUP01\"", "\"base\": \"MADEBASE\", \"romId\": { \"xmlId\": \"MADEUP01\""));
        await OpenAsync();

        PatchDraftOfferMessage offer = await drafter.LookAsync(Command("patchDraft.look"), carRomId: null);

        Assert.True(offer.CanDraft);
        Assert.Equal("", offer.RomId);
    }

    [Fact]
    public void TheHandChecks_HaveThisDraftsAddresses_AndAreInTheFile()
    {
        IReadOnlyList<string> toCheck = RunAndReadDraft().ToCheck;

        Assert.StartsWith("Free RAM, FFFF6810 to FFFF6FFF:", toCheck[0]);
        Assert.StartsWith("Free ROM, 6000 to DFFF:", toCheck[1]);
        Assert.StartsWith("Start-up function, 5010:", toCheck[2]);
        Assert.StartsWith("Block write function, 5102:", toCheck[3]);
        Assert.Contains($"ROM ID {MadeUpRom.RomId}: check it against what the ECU gives on connecting.", toCheck);
        Assert.Equal("FFFF6810 to FFFF6FFF (2032 bytes)", result.FreeRam);
        Assert.Equal("6000 to DFFF (32768 bytes)", result.FreeRom);
        Assert.Contains("Timing: Base Timing", result.Tables);
    }

    [Fact]
    public async Task Checked_TakesOnlyTheChecksOutOfTheFile()
    {
        PatchData before = RunAndReadDraft();

        // Something the user changed by hand has to stay.
        File.WriteAllText(DraftPath, File.ReadAllText(DraftPath).Replace("\"group\": \"MAF\"", "\"group\": \"My <own> & group\""));
        string text = File.ReadAllText(DraftPath).ReplaceLineEndings("\n");

        await drafter.SayCheckedAsync(Command("patchDraft.checked") with { ToCheck = before.ToCheck });

        Assert.Empty(ReadDraft().ToCheck);
        string withoutChecks = text[..text.IndexOf(",\n  \"toCheck\"", StringComparison.Ordinal)] + "\n}";
        Assert.Equal(withoutChecks, File.ReadAllText(DraftPath).ReplaceLineEndings("\n"));
        Assert.Equal([DraftPath], Directory.GetFiles(draftFolder));
    }

    [Fact]
    public async Task Checked_WithAnotherListThanTheFiles_IsRefused()
    {
        RunAndReadDraft();
        string text = File.ReadAllText(DraftPath);

        foreach (string[]? toCheck in new string[]?[] { null, [], ["Something else"] })
        {
            PatchDraftCommand command = Command("patchDraft.checked") with { ToCheck = toCheck };
            var ex = await Assert.ThrowsAsync<PatchRefusedException>(() => drafter.SayCheckedAsync(command));
            Assert.Contains("other things to check", ex.Message);
        }

        Assert.Equal(text, File.ReadAllText(DraftPath));
    }

    // A folder has the name the new text is written under first, so it can't be saved.
    [Fact]
    public async Task Checked_WhenTheFileCantBeWritten_LeavesItAsItWas()
    {
        PatchData draft = RunAndReadDraft();
        string text = File.ReadAllText(DraftPath);
        Directory.CreateDirectory(DraftPath + ".tmp");
        PatchDraftCommand command = Command("patchDraft.checked") with { ToCheck = draft.ToCheck };

        await Assert.ThrowsAnyAsync<Exception>(() => drafter.SayCheckedAsync(command));

        Assert.Equal(text, File.ReadAllText(DraftPath));
    }

    [Theory]
    [InlineData("another ROM")]
    [InlineData("no file")]
    [InlineData("broken file")]
    public async Task Checked_ThatDoesntFitWhatsThereNow_ChangesNothing(string whatsChanged)
    {
        PatchData draft = RunAndReadDraft();
        PatchDraftCommand command = Command("patchDraft.checked") with { ToCheck = draft.ToCheck };
        if (whatsChanged == "another ROM")
        {
            await OpenAsync();
        }
        else if (whatsChanged == "no file")
        {
            File.Delete(DraftPath);
        }
        else
        {
            File.WriteAllText(DraftPath, "{ \"toCheck\": [");
        }
        string? text = File.Exists(DraftPath) ? File.ReadAllText(DraftPath) : null;

        await Assert.ThrowsAnyAsync<Exception>(() => drafter.SayCheckedAsync(command));

        Assert.Equal(text, File.Exists(DraftPath) ? File.ReadAllText(DraftPath) : null);
    }

    // As after restarting RomTrace, and with another ROM that has the same ID text.
    [Fact]
    public async Task ADraftIsStillUnchecked_ForAnotherRomThatUsesIt_AfterARestart()
    {
        PatchData draft = RunAndReadDraft();
        rom[MadeUpRom.TimingAt] = 0x41;
        File.WriteAllBytes(romPath, rom);
        var restarted = new RomSession(() => folder, [new JsonDefinitionFormat()]);
        var patch = new OpenRomPatch(restarted, new RomPatcher(draftFolder, [new Sh2eProcessor()], [new Sh2eRunner()]));
        await restarted.RunAsync(new RomCommand("rom.open", File: romPath));

        await patch.LookAsync(new PatchCommand("patch.look", restarted.OpenRomNumber));

        Assert.Equal(draft.ToCheck, patch.State.ToCheck);
    }

    [Fact]
    public async Task Checked_ForAFileWithNothingToCheck_LeavesItAlone()
    {
        PatchData draft = RunAndReadDraft();
        PatchDraftCommand command = Command("patchDraft.checked") with { ToCheck = draft.ToCheck };
        await drafter.SayCheckedAsync(command);
        DateTime written = File.GetLastWriteTimeUtc(DraftPath);

        await drafter.SayCheckedAsync(command); // from another page, say

        Assert.Equal(written, File.GetLastWriteTimeUtc(DraftPath));
    }
}
