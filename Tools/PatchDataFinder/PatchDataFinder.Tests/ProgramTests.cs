using RomTrace.Definitions.Json;
using RomTrace.PatchMaker;
using RomTrace.PatchMaker.Sh;
using RomTrace.PatchMaker.ShRunner;
using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace PatchDataFinder.Tests;

/// <summary>
/// The whole command, on a made-up ROM. Most tests change one thing in the ROM first.
/// </summary>
public sealed class ProgramTests : IDisposable
{
    // Each test gets an empty folder of its own.
    private readonly string folder = Directory.CreateTempSubdirectory("PatchDataFinderTests").FullName;
    private readonly string romPath;
    private readonly string draftFolder;
    private readonly byte[] rom = MadeUpRom.Build();

    private readonly StringWriter output = new();
    private readonly StringWriter error = new();

    public ProgramTests()
    {
        romPath = Path.Combine(folder, "rom.bin");
        draftFolder = Path.Combine(folder, "new", "patch-data");
        WriteDefinition(MadeUpRom.Definition());
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string DraftPath => Path.Combine(draftFolder, MadeUpRom.InternalId + ".json");

    private void WriteDefinition(string text) => File.WriteAllText(Path.Combine(folder, "definition.json"), text);

    private int Run()
    {
        File.WriteAllBytes(romPath, rom);
        return Program.Run([romPath, folder, MadeUpRom.RomId, draftFolder], output, error);
    }

    private PatchData RunAndReadDraft()
    {
        int exitCode = Run();
        Assert.Equal("", error.ToString());
        Assert.Equal(0, exitCode);
        return PatchDataReader.Read(draftFolder, MadeUpRom.InternalId);
    }

    private void AssertNothingWritten(string reason)
    {
        Assert.Equal(1, Run());
        Assert.Contains(reason, error.ToString());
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
        Assert.DoesNotContain("Fuel Cut", output.ToString());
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
        var session = new RomSession(() => folder, [new JsonDefinitionFormat()]);
        var patch = new OpenRomPatch(session, new RomPatcher(draftFolder, [new Sh2eProcessor()], [new Sh2eRunner()]));
        await session.RunAsync(new RomCommand("rom.open", File: romPath));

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
        Assert.DoesNotContain("it isn't picked", output.ToString());
    }

    private void AssertLeftOut(string name, string reason)
    {
        Assert.DoesNotContain(RunAndReadDraft().Tables, table => table.Name == name);
        Assert.Contains($"{name}: {reason}", output.ToString());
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
        PatchableTable table = RunAndReadDraft().Tables.Single(table => table.Name == name);
        Assert.False(table.Picked);
        Assert.Empty(table.GoesWith);
        Assert.Contains($"{name}: it isn't picked, as the table that goes with it, {partner}, isn't in the draft.", output.ToString());
    }

    // The picked tables take 10 + 18 + 4 + C + C bytes (hex), and the patch's own marker 10.
    [Fact]
    public void TablesThatNeedMoreThanTheFreeRam_AreSomethingToCheck()
    {
        MakeMafTableLong(1000);

        RunAndReadDraft();

        Assert.Contains("The tables that are picked take FDC bytes (hex) and the free RAM has only 7F0, so pick fewer.", output.ToString());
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

        RunAndReadDraft();

        Assert.Contains("it isn't in this ROM", output.ToString());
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
    public void ARomWithoutADefinition_IsRefused()
    {
        rom[MadeUpRom.IdTextAt] = (byte)'X';
        AssertNothingWritten("None of the definitions");
    }

    [Fact]
    public void ARomWithAPatch_IsRefused()
    {
        var patch = new RomPatch(MadeUpRom.RomId, PatchNumber: 1, new MemoryRange(0xFFFF6800, 0x100), new MemoryRange(0x8000, 0x100), Tables: [], Pointers: []);
        PatchRecordWriter.Write(patch).CopyTo(rom, 0x8000);

        AssertNothingWritten("patch in it already");
    }

    [Fact]
    public void ItNeverWritesOverAFile()
    {
        Directory.CreateDirectory(draftFolder);
        File.WriteAllText(DraftPath, "mine");

        Assert.Equal(1, Run());

        Assert.Contains(DraftPath, error.ToString());
        Assert.Equal("mine", File.ReadAllText(DraftPath));
    }

    [Fact]
    public void ItNeverChangesTheRom()
    {
        RunAndReadDraft();
        Assert.Equal(MadeUpRom.Build(), File.ReadAllBytes(romPath));
    }

    [Fact]
    public void AFileThatIsntThere_IsSaid()
    {
        Assert.Equal(1, Program.Run([romPath, folder, MadeUpRom.RomId, draftFolder], output, error));
        Assert.Contains(romPath, error.ToString());
    }

    [Theory]
    [InlineData()]
    [InlineData("--help")]
    [InlineData("rom.bin", "definitions", "0102030405")]
    [InlineData("rom.bin", "", "0102030405", "out")]
    [InlineData("rom.bin", "definitions", "01020304", "out")]
    [InlineData("rom.bin", "definitions", "010203040G", "out")]
    public void WithWrongArguments_ItShowsTheUsage(params string[] args)
    {
        Assert.Equal(2, Program.Run(args, output, error));
        Assert.Contains("Usage: PatchDataFinder <ROM file>", error.ToString());
    }
}
