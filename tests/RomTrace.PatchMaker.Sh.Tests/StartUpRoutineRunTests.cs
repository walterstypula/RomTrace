using System.Buffers.Binary;

namespace RomTrace.PatchMaker.Sh.Tests;

/// <summary>
/// The start-up routine, run on a pretend processor in a
/// made-up ROM, as the ECU would run it.
/// </summary>
public class StartUpRoutineRunTests
{
    private const uint RamStart = 0xFFFF8000;
    private const byte RamBefore = 0x77;       // what the RAM holds before the run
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
    public void ATableOfOver32KBytes_IsCopiedWhole()
    {
        // Its length would be negative if it was read as a signed 2-byte number.
        var rom = new byte[0x30000];
        Array.Fill(rom, (byte)0x55);
        const int length = 0x9001;
        const uint cellsAt = 0x10200;
        for (int i = 0; i < length; i++)
        {
            rom[cellsAt + i] = (byte)(i * 7 + 3);
        }
        const uint routineAt = 0x2F000;
        const uint ramStart = 0xFFFF1000;
        PlaceEverything(rom, [new Table(cellsAt, length)], routineAt, ramStart, clearLength: 0x9020);
        var ecu = new PretendEcu(rom, RamBefore);

        ecu.Run(routineAt, mostSteps: 1_000_000);

        Assert.Equal(rom.AsSpan((int)cellsAt, length).ToArray(), ecu.RamAt(ramStart + MarkerSize, length));
    }

    [Fact]
    public void TheTablesAreCopiedByteByByte_AndTheMarkerIsWrittenLast()
    {
        PretendEcu ecu = Run(FourTables, 0x8004);

        List<RomWrite> byRoutine = WritesByRoutine(ecu);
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
    public void WhatTheOldFunctionDoes_HappensFirst_AndTheRoutineNeverWritesOutsidePatchRam()
    {
        PretendEcu ecu = Run(FourTables, 0x8004);

        for (int i = 0; i < ClearedLength; i++)
        {
            RomWrite write = ecu.Writes[i];
            Assert.Equal((RamStart + (uint)i, 1, 0u), (write.Address, write.Size, write.Value));
        }
        foreach (RomWrite write in WritesByRoutine(ecu))
        {
            bool inPatchRam = write.Address >= RamStart && write.Address + write.Size <= RamStart + PatchRamLength(FourTables);
            Assert.True(inPatchRam, $"The routine wrote {write.Size} bytes at {write.Address:X8}.");
        }
    }

    [Fact]
    public void TheRoutineReturnsToTheCaller_WithTheStackAndTheSavedRegistersAsBefore()
    {
        PretendEcu ecu = Run(FourTables, 0x8004);

        Assert.Equal(PretendEcu.Caller, ecu.Cpu.PR);
        ecu.AssertRegistersKept();
    }

    [Fact]
    public void TheCallToTheOldFunction_UsesTheStackOnlyForTheWayBack()
    {
        PretendEcu ecu = Run(FourTables, 0x8004);

        Assert.Equal(PretendEcu.Caller, ecu.LongAt(PretendEcu.StackTop - 4));
        ecu.AssertStackUnusedBelow(PretendEcu.StackTop - 4);
    }

    // Runs the routine on the made-up ROM, and checks all of what it left.
    private PretendEcu Run(IReadOnlyList<Table> tables, uint routineAt)
    {
        byte[] rom = MakeRom(tables, routineAt);
        var ecu = new PretendEcu(rom, RamBefore);

        ecu.Run(routineAt);

        AssertRam(ecu, rom, tables);
        ecu.AssertRegistersKept();
        return ecu;
    }

    private static void AssertRam(PretendEcu ecu, byte[] rom, IReadOnlyList<Table> tables)
    {
        // All of the RAM, so a write anywhere else shows too.
        var expected = new byte[ecu.Ram.Length];
        Array.Fill(expected, RamBefore);
        int patchAt = (int)(RamStart - PretendEcu.RamStart);
        Array.Clear(expected, patchAt, (int)ClearedLength); // the old function's clearing
        Array.Copy(rom, MarkerInRom, expected, patchAt, MarkerSize);
        int at = patchAt + MarkerSize;
        foreach (Table table in tables)
        {
            Array.Copy(rom, table.RomAddress, expected, at, table.Length);
            at += (table.Length + 3) / 4 * 4;
        }

        for (int i = 0; i < expected.Length; i++)
        {
            Assert.True(expected[i] == ecu.Ram[i], $"RAM at {PretendEcu.RamStart + (uint)i:X8} holds {ecu.Ram[i]:X2}, not {expected[i]:X2}.");
        }
    }

    private static uint PatchRamLength(IReadOnlyList<Table> tables) =>
        (uint)(MarkerSize + tables.Sum(table => (table.Length + 3) / 4 * 4));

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
        PretendEcu.Put(rom, OldFunctionAt, MadeUpFunctions.RamClearingFunction(ramStart, clearLength));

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

    // The old function clears byte by byte, so this many writes are its own.
    private static List<RomWrite> WritesByRoutine(PretendEcu ecu) => ecu.Writes.Skip((int)ClearedLength).ToList();
}
