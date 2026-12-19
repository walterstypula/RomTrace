using System.Buffers.Binary;
using RomTrace.PatchMaker.Sh;
using RomTrace.PatchMaker.Sh.Tests;
using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.PatchMaker.Tests;

/// <summary>
/// A patch that was really made, run on a pretend processor (see <see cref="PretendSh2e"/>): what
/// the start-up routine leaves in RAM has to be what the record and the marker say, and the block
/// write detour has to leave the function working. This is the check that the made patch and the
/// routines fit each other.
/// </summary>
public sealed class MadePatchRunsTests : IDisposable
{
    private const uint RamStart = 0xFFFF8000;
    private const int RamLength = 0x1000;
    private const uint ClearedFrom = 0xFFFF8002; // the free RAM of the made-up data file
    private const uint ClearedLength = 0xFFE;
    private const uint OldStartUpFunctionAt = 0x2000;
    private const uint BlockWriteAt = 0x3002;
    private const uint RestOfBlockWrite = 0x300C;

    private static readonly ChecksumReport GoodChecksums = new(ChecksumStatus.Good, "Good.");

    private readonly string folder = Directory.CreateTempSubdirectory("romtrace-patchrun-").FullName;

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
        uint startUpAt = BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan(0x1000, 4)); // the start-up pointer now
        PretendSh2e cpu = PretendEcu.Make(rom, RamStart, RamLength, ramFill: 0x77);
        PretendEcu.SetSavedRegisters(cpu);
        cpu.PC = startUpAt;

        cpu.RunUntil(PretendEcu.Caller);

        // The marker, then each table's bytes where the record says, all as the ROM has them.
        Assert.Equal(PatchMarker.AtKeyOn(patch).ToBytes(), cpu.Memory(patch.Ram.Start, PatchMarker.Size));
        foreach (PatchedTable table in patch.Tables)
        {
            Assert.Equal(rom.AsSpan((int)table.RomAddress, (int)table.Length).ToArray(), cpu.Memory(table.RamAddress, (int)table.Length));
        }
        // What isn't the marker or a table is what the ECU's own function left: zeros, but for
        // what is outside the free RAM.
        for (uint at = ClearedFrom; at < ClearedFrom + ClearedLength; at++)
        {
            if (!patch.Tables.Any(table => at >= table.RamAddress && at < table.RamAddress + table.Length) && !IsInMarker(patch, at))
            {
                Assert.True(0 == cpu.Memory(at, 1)[0], $"RAM at {at:X8} should be what the ECU left (0).");
            }
        }
        Assert.Equal(new byte[] { 0x77, 0x77 }, cpu.Memory(RamStart, 2)); // before the free RAM: not touched

        Assert.Equal(PretendEcu.StackTop, cpu.R[15]);
        for (int register = 8; register <= 14; register++)
        {
            Assert.Equal(PretendEcu.Sentinel(register), cpu.R[register]);
        }
        // What the routine itself wrote in RAM is inside the patch's RAM.
        int length = new Sh2eProcessor().StartUpRoutineLength;
        IEnumerable<PretendWrite> byRoutine = cpu.Writes.Where(write => write.Pc >= startUpAt && write.Pc < startUpAt + length && write.Address < 0xFFFFF000);
        Assert.NotEmpty(byRoutine);
        Assert.All(byRoutine, write => Assert.True(
            write.Address >= patch.Ram.Start && write.Address + write.Size <= patch.Ram.End,
            $"The routine wrote at {write.Address:X8}, outside its RAM."));
    }

    [Fact]
    public void TheBlockWriteJump_RunsTheFunction_WithTheMaskRaised_AndGivesBackItsResult()
    {
        (byte[] rom, _) = MakePatch(MadeUpRom.All);
        PretendSh2e cpu = PretendEcu.Make(rom, RamStart, RamLength, ramFill: 0x77);
        PretendEcu.SetSavedRegisters(cpu);
        cpu.SR = 0x001; // no mask, the T bit set
        cpu.PC = BlockWriteAt;

        // The function's own code is called from the routine, with the mask already raised.
        cpu.RunUntil(RestOfBlockWrite);
        Assert.Equal(0x0E1u, cpu.SR);
        Assert.Equal(PretendEcu.StackTop - 8 - 12, cpu.R[15]); // two numbers of the routine, three registers of the function
        Assert.Equal(0u, cpu.R[5]);
        Assert.Equal(1u, cpu.R[6]);

        cpu.RunUntil(PretendEcu.Caller);
        Assert.Equal(0x42u, cpu.R[0]);
        Assert.Equal(0x001u, cpu.SR);
        Assert.Equal(PretendEcu.StackTop, cpu.R[15]);
        Assert.Equal(PretendEcu.Caller, cpu.PR);
        for (int register = 8; register <= 14; register++)
        {
            Assert.Equal(PretendEcu.Sentinel(register), cpu.R[register]);
        }
    }

    [Fact]
    public void ATakenOutPatch_RunsAsTheOriginalDid()
    {
        (byte[] rom, _) = MakePatch(MadeUpRom.All);
        byte[] original = RomPatcher.TakeOut(rom);
        PretendSh2e cpu = PretendEcu.Make(original, RamStart, RamLength, ramFill: 0x77);
        PretendEcu.SetSavedRegisters(cpu);
        cpu.PC = BlockWriteAt;
        cpu.SR = 0x0F0;

        cpu.RunUntil(PretendEcu.Caller);

        // Without the jump the function runs as it always did, at whatever mask it was called.
        Assert.Equal(0x42u, cpu.R[0]);
        Assert.Equal(0x0F0u, cpu.SR);
        Assert.Equal(PretendEcu.StackTop, cpu.R[15]);
        Assert.DoesNotContain(cpu.Writes, write => write.Address >= RamStart && write.Address < RamStart + RamLength);
    }

    private static bool IsInMarker(RomPatch patch, uint at) => at >= patch.Ram.Start && at < patch.Ram.Start + PatchMarker.Size;

    // A made-up ROM with a start-up function that clears the free RAM and spoils R0 to R7, and the
    // rest of a block write function that pops what its start pushed and answers 0x42.
    private (byte[] Rom, RomPatch Patch) MakePatch(IReadOnlyList<string> tables)
    {
        byte[] rom = MadeUpRom.Make();
        PretendEcu.Put(rom, OldStartUpFunctionAt, PretendEcu.RamClearingFunction(ClearedFrom, ClearedLength));
        MadeUpRom.Put(rom, (int)RestOfBlockWrite, "6CF6 6DF6 6EF6 000B E042"); // pop R12, R13, R14; rts; mov #0x42,R0

        string dataFolder = Path.Combine(folder, "patch-data");
        Directory.CreateDirectory(dataFolder);
        File.WriteAllText(Path.Combine(dataFolder, PatchDataText.InternalId + ".json"), PatchDataText.Good);
        var patcher = new RomPatcher(dataFolder, [new Sh2eProcessor()]);
        PatchData data = patcher.ReadData(PatchDataText.InternalId);

        byte[] patched = patcher.Make(rom, data, GoodChecksums, Defined(), tables);
        return (patched, PatchRecordFinder.Find(patched).Patch!);
    }

    private static List<TableDefinition> Defined() =>
    [
        Defined(MadeUpRom.Timing, 0x5000, 15, "uint8"),
        Defined(MadeUpRom.TimingB, 0x5010, 15, "uint8"),
        Defined(MadeUpRom.Fuel, 0x5020, 6, "uint16"),
        Defined(MadeUpRom.Idle, 0x5030, 1, "float"),
    ];

    private static TableDefinition Defined(string name, int address, int count, string storage) => new()
    {
        Name = name,
        Category = "Test",
        Kind = TableKind.Table2D,
        SizeX = count,
        Cells = new StoredValues(address, count, StorageType.Parse(storage, "big"), null!),
    };
}
