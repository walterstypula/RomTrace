using System.Buffers.Binary;

namespace RomTrace.PatchMaker.Sh.Tests;

/// <summary>
/// The start-up routine, run on a pretend processor (see <see cref="PretendSh2e"/>) in a
/// made-up ROM, as the ECU would run it.
/// </summary>
public class StartUpRoutineRunTests
{
    private const uint RamStart = 0xFFFF8000;
    private const int RamLength = 0x200;
    private const byte RamBefore = 0x77;       // what the RAM beyond the cleared part holds
    private const uint ClearedLength = 0x80;   // what the ECU's own function clears
    private const uint OldFunctionAt = 0x2000;
    private const uint RecordAt = 0x9000;
    private const uint MarkerInRom = 0x9100;
    private const int MarkerSize = 16;

    // The record puts the number of tables 18 bytes in, and the list 56 bytes in, 16 for each.
    private const int TableCountAt = 18;
    private const int TablesAt = 56;
    private const int TableEntryLength = 16;

    private readonly Sh2eProcessor processor = new();

    private sealed record Table(uint RomAddress, int Length);

    // Odd addresses and odd lengths, as the ECU's one-byte tables are.
    private static readonly Table[] FourTables = [new(0x5001, 3), new(0x5101, 1), new(0x5203, 7), new(0x5300, 12)];

    public static TheoryData<uint> RoutineAddresses => new() { 0x8000u, 0x8004u };

    [Theory]
    [MemberData(nameof(RoutineAddresses))]
    public void SeveralTables_AreCopiedRight_WhateverTheOldFunctionDid(uint routineAt)
    {
        Run(FourTables, routineAt);
    }

    [Fact]
    public void OneTableOfOneByteAtAnOddAddress_IsCopiedRight()
    {
        Run([new Table(0x5FFF, 1)], 0x8004);
    }

    [Fact]
    public void ManyTables_OfEveryLengthFromOneToNine_AreCopiedRight()
    {
        var tables = new List<Table>();
        for (int i = 1; i <= 9; i++)
        {
            tables.Add(new Table((uint)(0x5000 + i * 0x20 + i % 2), i));
        }
        Run(tables, 0x8004);
    }

    [Fact]
    public void ATableOf64KBytesOrMore_IsStillCopiedWholeAsALong()
    {
        // The length is a whole 4-byte number, not a 2-byte one.
        var rom = new byte[0x30000];
        Array.Fill(rom, (byte)0x55);
        const int length = 0x10001;
        const uint cellsAt = 0x10200;
        for (int i = 0; i < length; i++)
        {
            rom[cellsAt + i] = (byte)(i * 7 + 3);
        }
        Table[] tables = [new Table(cellsAt, length)];
        const uint ramLength = 0x10100;
        const uint ramStart = 0xFFFE0000;
        PretendSh2e cpu = Prepare(rom, tables, 0x2F000, ramStart, ramLength, clearLength: 0x10020);
        cpu.PC = 0x2F000;

        cpu.RunUntil(PretendEcu.Caller, mostSteps: 2_000_000);

        Assert.Equal(rom.AsSpan((int)cellsAt, length).ToArray(), cpu.Memory(ramStart + 16, length));
    }

    [Fact]
    public void TheTablesAreCopiedByteByByte_AndTheMarkerIsWrittenLast()
    {
        PretendSh2e cpu = Run(FourTables, 0x8004);

        List<PretendWrite> byRoutine = WritesBy(cpu, 0x8004, processor.StartUpRoutineLength).Where(IsInRam).ToList();
        // First every byte of every table, then the marker in four long writes.
        int bytesOfTables = FourTables.Sum(table => table.Length);
        Assert.Equal(bytesOfTables + 4, byRoutine.Count);
        Assert.All(byRoutine.Take(bytesOfTables), write => Assert.Equal(1, write.Size));
        Assert.All(byRoutine.Take(bytesOfTables), write => Assert.True(write.Address >= RamStart + MarkerSize));
        Assert.Equal(
            [RamStart, RamStart + 4, RamStart + 8, RamStart + 12],
            byRoutine.Skip(bytesOfTables).Select(write => write.Address));
        Assert.All(byRoutine.Skip(bytesOfTables), write => Assert.Equal(4, write.Size));
    }

    [Fact]
    public void WhatTheOldFunctionDoes_HappensFirst_AndTheRoutineNeverWritesOutsidePatchRamOrTheStack()
    {
        PretendSh2e cpu = Run(FourTables, 0x8004);

        int lastOfOld = cpu.Writes.FindLastIndex(write => IsIn(write.Pc, OldFunctionAt, PretendEcu.RamClearingFunctionLength));
        int firstInRamOfRoutine = cpu.Writes.FindIndex(write => IsInRam(write) && IsIn(write.Pc, 0x8004, processor.StartUpRoutineLength));
        Assert.True(lastOfOld >= 0, "The old function never ran.");
        Assert.True(lastOfOld < firstInRamOfRoutine, "The routine wrote before the old function was done.");

        foreach (PretendWrite write in WritesBy(cpu, 0x8004, processor.StartUpRoutineLength))
        {
            bool inPatchRam = write.Address >= RamStart && write.Address + write.Size <= RamStart + PatchRamLength(FourTables);
            bool onStack = write.Address < PretendEcu.StackTop && write.Address >= PretendEcu.StackTop - 16;
            Assert.True(inPatchRam || onStack, $"The routine wrote {write.Size} bytes at {write.Address:X8}.");
        }
    }

    [Fact]
    public void TheRoutineReturnsToTheCaller_WithTheStackAndTheSavedRegistersAsBefore()
    {
        PretendSh2e cpu = Run(FourTables, 0x8004);

        Assert.Equal(PretendEcu.Caller, cpu.PC);
        Assert.Equal(PretendEcu.Caller, cpu.PR);
        Assert.Equal(PretendEcu.StackTop, cpu.R[15]);
        for (int register = 8; register <= 14; register++)
        {
            Assert.Equal(PretendEcu.Sentinel(register), cpu.R[register]);
        }
        // Nothing above the stack's top was touched.
        Assert.DoesNotContain(cpu.Writes, write => write.Address >= PretendEcu.StackTop);
        Assert.Equal(Enumerable.Repeat((byte)0x99, 256).ToArray(), cpu.Memory(PretendEcu.StackTop, 256));
    }

    [Fact]
    public void TheCallToTheOldFunction_UsesTheStackOnlyForTheWayBack()
    {
        PretendSh2e cpu = Run(FourTables, 0x8004);

        PretendWrite[] onStack = cpu.Writes.Where(write => write.Address >= 0xFFFFF000).ToArray();
        Assert.Single(onStack);
        Assert.Equal(PretendEcu.Caller, onStack[0].Value);
        Assert.Equal(PretendEcu.StackTop - 4, onStack[0].Address);
    }

    // Runs the routine on the made-up ROM, and checks all of what it left.
    private PretendSh2e Run(IReadOnlyList<Table> tables, uint routineAt)
    {
        byte[] rom = MakeRom(tables, routineAt);
        PretendSh2e cpu = PretendEcu.Make(rom, RamStart, RamLength, RamBefore);
        PretendEcu.SetSavedRegisters(cpu);
        cpu.PC = routineAt;

        cpu.RunUntil(PretendEcu.Caller);

        AssertRam(cpu, rom, tables);
        Assert.Equal(PretendEcu.StackTop, cpu.R[15]);
        for (int register = 8; register <= 14; register++)
        {
            Assert.Equal(PretendEcu.Sentinel(register), cpu.R[register]);
        }
        return cpu;
    }

    private static void AssertRam(PretendSh2e cpu, byte[] rom, IReadOnlyList<Table> tables)
    {
        var expected = new byte[RamLength];
        Array.Fill(expected, RamBefore);
        Array.Clear(expected, 0, (int)ClearedLength); // the old function's clearing
        Array.Copy(rom, MarkerInRom, expected, 0, MarkerSize);
        int at = MarkerSize;
        foreach (Table table in tables)
        {
            Array.Copy(rom, table.RomAddress, expected, at, table.Length);
            at += (table.Length + 3) / 4 * 4;
        }

        byte[] actual = cpu.Memory(RamStart, RamLength);
        for (int i = 0; i < RamLength; i++)
        {
            Assert.True(expected[i] == actual[i], $"RAM at {RamStart + (uint)i:X8} holds {actual[i]:X2}, not {expected[i]:X2}.");
        }
    }

    private static uint PatchRamLength(IReadOnlyList<Table> tables) =>
        (uint)(MarkerSize + tables.Sum(table => (table.Length + 3) / 4 * 4));

    private PretendSh2e Prepare(byte[] rom, IReadOnlyList<Table> tables, uint routineAt, uint ramStart, uint ramLength, uint clearLength)
    {
        PlaceEverything(rom, tables, routineAt, ramStart, clearLength);
        PretendSh2e cpu = PretendEcu.Make(rom, ramStart, (int)ramLength, RamBefore);
        PretendEcu.SetSavedRegisters(cpu);
        return cpu;
    }

    private byte[] MakeRom(IReadOnlyList<Table> tables, uint routineAt)
    {
        var rom = new byte[0x10000];
        Array.Fill(rom, (byte)0x55); // so a byte read from where it shouldn't be shows
        for (int t = 0; t < tables.Count; t++)
        {
            for (int i = 0; i < tables[t].Length; i++)
            {
                rom[tables[t].RomAddress + i] = (byte)(i * 37 + 11 + t * 53);
            }
        }
        PlaceEverything(rom, tables, routineAt, RamStart, ClearedLength);
        return rom;
    }

    // The old function, the record's list of tables, the marker and the routine.
    private void PlaceEverything(byte[] rom, IReadOnlyList<Table> tables, uint routineAt, uint ramStart, uint clearLength)
    {
        PretendEcu.Put(rom, OldFunctionAt, PretendEcu.RamClearingFunction(ramStart, clearLength));

        BinaryPrimitives.WriteUInt16BigEndian(rom.AsSpan((int)RecordAt + TableCountAt), (ushort)tables.Count);
        uint ramAt = ramStart + MarkerSize;
        for (int i = 0; i < tables.Count; i++)
        {
            Span<byte> entry = rom.AsSpan((int)RecordAt + TablesAt + i * TableEntryLength, TableEntryLength);
            BinaryPrimitives.WriteUInt32BigEndian(entry, tables[i].RomAddress);
            BinaryPrimitives.WriteUInt32BigEndian(entry[4..], ramAt);
            BinaryPrimitives.WriteUInt32BigEndian(entry[8..], (uint)tables[i].Length);
            entry[12] = 1;
            ramAt += (uint)((tables[i].Length + 3) / 4 * 4);
        }
        for (int i = 0; i < MarkerSize; i++)
        {
            rom[MarkerInRom + i] = (byte)(0xA0 + i);
        }

        var places = new StartUpPlaces(
            OldFunction: OldFunctionAt,
            TableCount: RecordAt + TableCountAt,
            Tables: RecordAt + TablesAt,
            MarkerInRom: MarkerInRom,
            MarkerInRam: ramStart);
        PretendEcu.Put(rom, routineAt, processor.MakeStartUpRoutine(routineAt, places));
    }

    private static IEnumerable<PretendWrite> WritesBy(PretendSh2e cpu, uint routineAt, int length) =>
        cpu.Writes.Where(write => IsIn(write.Pc, routineAt, length));

    private static bool IsIn(uint address, uint start, int length) => address >= start && address < start + length;

    private static bool IsInRam(PretendWrite write) => write.Address >= RamStart && write.Address < RamStart + RamLength;
}
