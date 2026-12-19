using System.Buffers.Binary;
using System.Text;
using RomTrace.PatchRecord;

namespace RomTrace.LiveTuning.Tests;

/// <summary>
/// A made-up 64 KB ROM with a patch's record in it, and its definition. The patch covers every
/// table but Idle. There's no program in it.
/// </summary>
internal static class PatchedRom
{
    public const string RomId = "2F12785206"; // the one the simulator gives
    public const uint PatchNumber = 1234;

    public const string Timing = "Test Timing"; // 15 cells of 1 byte
    public const string Fuel = "Test Fuel";     // 40 cells of 2 bytes, so it takes three requests
    public const string FuelToo = "Test Fuel Too"; // the same cells as fuel, with a lower limit, when asked for
    public const string Boost = "Test Boost";   // 8 cells of 4 bytes
    public const string Idle = "Test Idle";     // 4 cells the patch doesn't cover

    public const int TimingAt = 0x3040;
    public const int FuelAt = 0x3140;
    public const int BoostAt = 0x3240;
    private const int IdleAt = 0x3320;

    // The tables' copies go one after another, straight after the marker's 16 bytes.
    public const uint RamAt = 0xFFFF8000;
    public const uint TimingRamAt = RamAt + 16;
    public const uint FuelRamAt = TimingRamAt + 16; // timing is filled out to a multiple of 4
    public const uint BoostRamAt = FuelRamAt + 80;
    private const uint RamLength = 16 + 16 + 80 + 32;

    private const int IdTextAt = 0x2000;
    public const int AxisAt = 0x3000; // all the tables' axes are the same numbers
    private const int PointersAt = 0x4000;
    private const int RecordAt = 0x8000;

    public static byte[] WithoutPatch()
    {
        var rom = new byte[0x10000];
        rom.AsSpan().Fill(0xFF); // empty flash memory is all FF
        Encoding.ASCII.GetBytes(RomId).CopyTo(rom, IdTextAt);
        for (int i = 0; i < 8; i++)
        {
            rom[AxisAt + i] = (byte)(10 + i);
        }
        for (int i = 0; i < 15; i++)
        {
            rom[TimingAt + i] = (byte)(40 + i); // 10 degrees and up
        }
        for (int i = 0; i < 40; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(rom.AsSpan(FuelAt + i * 2), (ushort)(11000 + i * 100));
        }
        for (int i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteSingleBigEndian(rom.AsSpan(BoostAt + i * 4), 2.5f + i);
        }
        for (int i = 0; i < 4; i++)
        {
            rom[IdleAt + i] = (byte)(100 - i);
        }
        return rom;
    }

    public static byte[] Make(uint patchNumber = PatchNumber)
    {
        byte[] rom = WithoutPatch();
        List<PatchedTable> tables =
        [
            new(TimingAt, TimingRamAt, 15, 1),
            new(FuelAt, FuelRamAt, 80, 2),
            new(BoostAt, BoostRamAt, 32, 4),
        ];
        var pointers = new List<ChangedPointer>();
        foreach (PatchedTable table in tables)
        {
            uint address = (uint)(PointersAt + pointers.Count * 4);
            BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan((int)address), table.RamAddress);
            pointers.Add(new ChangedPointer(address, Before: table.RomAddress, Now: table.RamAddress));
        }

        var patch = new RomPatch(RomId, patchNumber, new MemoryRange(RamAt, RamLength), new MemoryRange(RecordAt, 0), tables, pointers);
        // The record's own length is the space the patch filled, and is only known once written.
        uint recordLength = (uint)PatchRecordWriter.Write(patch).Length;
        patch = patch with { RomSpace = new MemoryRange(RecordAt, recordLength) };
        PatchRecordWriter.Write(patch).CopyTo(rom, RecordAt);
        return rom;
    }

    public static byte[] WithDamagedPatch()
    {
        byte[] rom = Make();
        rom[RecordAt + 60] ^= 0x01; // in the first table's entry
        return rom;
    }

    public static string Definition(bool fuelTwice = false) => $$"""
        {
          "formatVersion": 1,
          "roms": [
            {
              "romId": { "xmlId": "{{RomId}}", "internalIdAddress": "{{IdTextAt:X}}", "internalIdString": "{{RomId}}", "ecuId": "{{RomId}}", "make": "Made", "model": "Up", "memModel": "SH7058", "fileSize": "64kb" },
              "tables": [
                {{Table(Timing, "uint8", 5, 3, TimingAt, "x/2-10", "(x+10)*2", 50)}},
                {{Table(Fuel, "uint16", 8, 5, FuelAt, "x/1000", "x*1000", 20)}},
                {{(fuelTwice ? Table(FuelToo, "uint16", 8, 5, FuelAt, "x/1000", "x*1000", 16) + "," : "")}}
                {{Table(Boost, "float", 4, 2, BoostAt, "x", "x", 15)}},
                {{Table(Idle, "uint8", 2, 2, IdleAt, "x*10", "x/10", 2000)}}
              ]
            }
          ]
        }
        """;

    private static string Table(string name, string storage, int sizeX, int sizeY, int address, string expression, string toByte, int max) => $$"""
        {
          "type": "3D", "name": "{{name}}", "category": "Test", "storageType": "{{storage}}", "endian": "big",
          "sizeX": {{sizeX}}, "sizeY": {{sizeY}}, "storageAddress": "{{address:X}}",
          "scalings": [{ "units": "made up", "expression": "{{expression}}", "toByte": "{{toByte}}", "format": "0.00", "fineIncrement": 1, "coarseIncrement": 2, "min": -10, "max": {{max}} }],
          "tables": [{{Axis("X Axis")}}, {{Axis("Y Axis")}}]
        }
        """;

    private static string Axis(string type) => $$"""
        { "type": "{{type}}", "name": "{{type}}", "storageType": "uint8", "endian": "big", "storageAddress": "{{AxisAt:X}}",
          "scalings": [{ "units": "made up", "expression": "x", "toByte": "x", "format": "0", "fineIncrement": 1, "coarseIncrement": 2 }] }
        """;
}
