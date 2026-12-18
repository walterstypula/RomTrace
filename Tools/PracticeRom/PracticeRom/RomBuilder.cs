using System.Buffers.Binary;
using System.Text;
using RomTrace.PatchRecord;

namespace PracticeRom;

/// <summary>
/// Makes the bytes of the practice ROM: made-up tables, and the record of a patch that covers
/// all of them but one. There's no program in it.
/// </summary>
public static class RomBuilder
{
    /// <param name="patchNumber">the number that tells this patch from others of the same ROM</param>
    public static byte[] Build(uint patchNumber)
    {
        var rom = new byte[RomLayout.RomSize];
        rom.AsSpan().Fill(0xFF); // empty flash memory is all FF
        Encoding.ASCII.GetBytes(RomLayout.RomId).CopyTo(rom, RomLayout.IdTextAt);

        WriteTables(rom);
        WritePatch(rom, patchNumber);
        return rom;
    }

    private static void WriteTables(byte[] rom)
    {
        // Stored as (degrees + 10) * 2, so 40 is 10 degrees.
        WriteFloats(rom, RomLayout.TimingLoadsAt, [0.5f, 1.0f, 1.5f, 2.0f, 2.5f]);
        WriteUInt16s(rom, RomLayout.TimingSpeedsAt, [1000, 3000, 5000]);
        byte[] timing =
        [
            60, 56, 50, 44, 40,
            80, 72, 64, 54, 46,
            88, 80, 70, 60, 50,
        ];
        timing.CopyTo(rom, RomLayout.TimingAt);

        // Stored as the A/F times 1000.
        WriteFloats(rom, RomLayout.FuelLoadsAt, [0.5f, 1.0f, 1.5f, 2.0f]);
        WriteUInt16s(rom, RomLayout.FuelSpeedsAt, [1000, 3000, 5000]);
        WriteUInt16s(rom, RomLayout.FuelAt,
        [
            14700, 14700, 13500, 12500,
            14700, 14000, 12500, 11500,
            14000, 13000, 11500, 11000,
        ]);

        WriteUInt16s(rom, RomLayout.BoostSpeedsAt, [2000, 3000, 4000, 5000]);
        WriteFloats(rom, RomLayout.BoostThrottlesAt, [50, 100]);
        WriteFloats(rom, RomLayout.BoostAt,
        [
            2.0f, 4.5f, 6.0f, 5.5f,
            5.0f, 10.25f, 13.5f, 12.0f,
        ]);

        // Temperatures stored as C + 40, and engine speeds as rpm / 10.
        byte[] temperatures = [20, 40, 80, 120];
        temperatures.CopyTo(rom, RomLayout.IdleTemperaturesAt);
        byte[] idle = [150, 130, 100, 80];
        idle.CopyTo(rom, RomLayout.IdleAt);
    }

    private static void WritePatch(byte[] rom, uint patchNumber)
    {
        List<PatchedTable> tables = PatchedTables();
        PatchedTable lastTable = tables[^1];
        uint ramLength = (uint)(lastTable.RamAddress + lastTable.LengthInRam - RomLayout.RamAt);

        // Each pointer led to its table in the ROM, and now leads to the copy in RAM.
        var pointers = new List<ChangedPointer>();
        foreach (PatchedTable table in tables)
        {
            uint address = (uint)(RomLayout.PointersAt + pointers.Count * 4);
            BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan((int)address), table.RamAddress);
            pointers.Add(new ChangedPointer(address, Before: table.RomAddress, Now: table.RamAddress));
        }

        var patch = new RomPatch(
            RomLayout.RomId,
            patchNumber,
            new MemoryRange(RomLayout.RamAt, ramLength),
            new MemoryRange(RomLayout.RecordAt, 0),
            tables,
            pointers);

        // The record is all the patch put in empty ROM, so its own length is the space it filled.
        // That's only known once it's written, and writing the real number doesn't change it.
        uint recordLength = (uint)PatchRecordWriter.Write(patch).Length;
        patch = patch with { RomSpace = new MemoryRange(RomLayout.RecordAt, recordLength) };
        PatchRecordWriter.Write(patch).CopyTo(rom, RomLayout.RecordAt);
    }

    // The tables' copies go one after another in RAM, straight after the marker.
    private static List<PatchedTable> PatchedTables()
    {
        var tables = new List<PatchedTable>();
        uint ramAddress = RomLayout.RamAt + PatchMarker.Size;
        AddTable(RomLayout.TimingAt, cells: 15, valueSize: 1);
        AddTable(RomLayout.FuelAt, cells: 12, valueSize: 2);
        AddTable(RomLayout.BoostAt, cells: 8, valueSize: 4);
        return tables;

        void AddTable(int romAddress, uint cells, byte valueSize)
        {
            var table = new PatchedTable((uint)romAddress, ramAddress, cells * valueSize, valueSize);
            tables.Add(table);
            ramAddress += (uint)table.LengthInRam;
        }
    }

    private static void WriteUInt16s(byte[] rom, int address, ushort[] values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(rom.AsSpan(address + i * 2), values[i]);
        }
    }

    private static void WriteFloats(byte[] rom, int address, float[] values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteSingleBigEndian(rom.AsSpan(address + i * 4), values[i]);
        }
    }
}
