using System.Buffers.Binary;
using RomTrace.PatchMaker.Sh;
using RomTrace.PatchMaker.Sh.Tests;
using RomTrace.PatchMaker.ShRunner;
using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.PatchMaker.Tests;

/// <summary>
/// A patch that was really made, run on a pretend processor: what the start-up routine leaves in
/// RAM has to be what the record and the marker say, and the block write detour has to leave the
/// function working. The results are looked at here, not by the check that's part of making a
/// patch, so that one is checked too.
/// </summary>
public sealed class MadePatchRunsTests : IDisposable
{
    private const uint ClearedFrom = 0xFFFF8002; // the free RAM of the made-up data file
    private const uint ClearedLength = 0xFFE;
    private const int OldStartUpFunctionAt = 0x2000;
    private const uint BlockWriteAt = 0x3002;
    private const byte RamBefore = 0x77;
    private const int Seed = 3; // the interrupt level is 3 with this one

    private static readonly ChecksumReport GoodChecksums = new(ChecksumStatus.Good, "Good.");

    private readonly string folder = Directory.CreateTempSubdirectory("romtrace-patchrun-").FullName;
    private readonly Sh2eRunner runner = new();

    public void Dispose() => Directory.Delete(folder, recursive: true);

    public static TheoryData<string> Choices => new()
    {
        string.Join('|', MadeUpRom.All),
        MadeUpRom.Idle,
        MadeUpRom.Fuel,
        MadeUpRom.Timing + "|" + MadeUpRom.TimingB,
    };

    [Theory]
    [MemberData(nameof(Choices))]
    public void TheStartUpRoutine_PutsTheMarkerAndEveryPickedTableInRam(string choice)
    {
        (byte[] rom, RomPatch patch) = MakePatch(choice.Split('|'));

        RomRun run = Run(rom, BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan(0x1000, 4))); // the start-up pointer now

        // What isn't the marker or a table is what the ECU's own function left: zeros in the free
        // RAM, and what was there before outside it.
        byte[] expected = FilledRam();
        expected.AsSpan(InRam(ClearedFrom), (int)ClearedLength).Clear();
        PatchMarker.AtKeyOn(patch).ToBytes().CopyTo(expected, InRam(patch.Ram.Start));
        foreach (PatchedTable table in patch.Tables)
        {
            rom.AsSpan((int)table.RomAddress, (int)table.Length).CopyTo(expected.AsSpan(InRam(table.RamAddress)));
        }
        Assert.Equal(expected, run.Ram);

        // The ECU's function cleared byte by byte. What came after that is by the routine, and is
        // all inside the patch's RAM.
        List<RomWrite> byRoutine = run.Writes.Skip((int)ClearedLength).ToList();
        Assert.NotEmpty(byRoutine);
        Assert.All(byRoutine, write => Assert.True(
            write.Address >= patch.Ram.Start && write.Address + write.Size <= patch.Ram.End,
            $"The routine wrote at {write.Address:X8}, outside its RAM."));
    }

    [Fact]
    public void TheBlockWriteJump_RunsTheFunction_WithInterruptsHeldOff_AndGivesBackItsResult()
    {
        (byte[] rom, _) = MakePatch(MadeUpRom.All);

        RomRun run = Run(rom, BlockWriteAt);

        AssertBlockWasWritten(run);
        Assert.All(run.Writes, write => Assert.True(write.InterruptsHeldOff));
    }

    [Fact]
    public void ATakenOutPatch_RunsAsTheOriginalDid()
    {
        (byte[] rom, _) = MakePatch(MadeUpRom.All);

        RomRun run = Run(RomPatcher.TakeOut(rom), BlockWriteAt);

        AssertBlockWasWritten(run);
        Assert.All(run.Writes, write => Assert.False(write.InterruptsHeldOff)); // as it always was
    }

    // The made-up function copies 8 bytes to FFFF7100 and puts their sum after them.
    private void AssertBlockWasWritten(RomRun run)
    {
        Assert.Equal(0x42u, run.Answer);
        Assert.Equal(Seed, run.InterruptLevel);
        byte[] expected = FilledRam();
        expected[InRam(0xFFFF7108)] = unchecked((byte)(8 * RamBefore));
        Assert.Equal(expected, run.Ram);
        Assert.Equal(9, run.Writes.Count);
    }

    private RomRun Run(byte[] rom, uint function)
    {
        RomRun run = runner.Run(rom, function, FilledRam(), Seed, mostSteps: 100_000);
        Assert.Null(run.Problem); // so the stack and the registers are as they were too
        return run;
    }

    private byte[] FilledRam() => Enumerable.Repeat(RamBefore, runner.RamLength).ToArray();

    private int InRam(uint address) => (int)(address - runner.RamStart);

    // A made-up ROM with a start-up function that clears the free RAM and spoils R0 to R7.
    private (byte[] Rom, RomPatch Patch) MakePatch(IReadOnlyList<string> tables)
    {
        byte[] rom = MadeUpRom.Make();
        MadeUpFunctions.RamClearingFunction(ClearedFrom, ClearedLength).CopyTo(rom, OldStartUpFunctionAt);

        string dataFolder = Path.Combine(folder, "patch-data");
        Directory.CreateDirectory(dataFolder);
        File.WriteAllText(Path.Combine(dataFolder, PatchDataText.InternalId + ".json"), PatchDataText.Good);
        var patcher = new RomPatcher(dataFolder, [new Sh2eProcessor()], [runner]);
        PatchData data = patcher.ReadData(PatchDataText.InternalId);

        byte[] patched = patcher.Make(rom, data, GoodChecksums, MadeUpTables.Defined(), tables);
        return (patched, PatchRecordFinder.Find(patched).Patch!);
    }
}
