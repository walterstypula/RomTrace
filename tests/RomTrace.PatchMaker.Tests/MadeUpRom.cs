using System.Text;

namespace RomTrace.PatchMaker.Tests;

/// <summary>
/// A made-up 64 KB ROM that fits the made-up data file, and its definition. There's no real
/// program in it, only what the data file names, and two small functions that can be run.
/// </summary>
internal static class MadeUpRom
{
    public const string Timing = "Test Timing";
    public const string TimingB = "Test Timing B"; // goes with the first
    public const string Fuel = "Test Fuel";
    public const string Idle = "Test Idle/Cruise (Warm)"; // one cell of 4 bytes, read by two pointers

    public static readonly string[] All = [Timing, TimingB, Fuel, Idle];

    public const int IdTextAt = 0x2800;
    public const int TimingAt = 0x5000;

    public const int RestOfBlockWriteAt = 0x300C;

    // Copies 8 bytes from FFFF7000 to FFFF7100, outside the free RAM, and puts their sum after
    // them. It answers 0x42. The start of the function left 0 in R5 and 1 in R6.
    private const string RestOfBlockWrite =
        "D207" +  // mov.l @(302C),R2   where to copy from
        "D308" +  // mov.l @(3030),R3   where to
        "E408" +  // mov #8,R4          how many bytes
        "6124" +  // mov.b @R2+,R1      the loop
        "2310" +  // mov.b R1,@R3
        "336C" +  // add R6,R3          on by 1
        "351C" +  // add R1,R5          the sum
        "4410" +  // dt R4
        "8BF9" +  // bf the loop
        "2350" +  // mov.b R5,@R3
        "6CF6" +  // mov.l @R15+,R12    what the start put on the stack
        "6DF6" +  // mov.l @R15+,R13
        "6EF6" +  // mov.l @R15+,R14
        "000B" +  // rts
        "E042" +  // mov #0x42,R0       runs before the rts goes
        "0009" +  // nop                so the next is on a multiple of 4
        "FFFF7000" +
        "FFFF7100";

    public static byte[] Make()
    {
        var rom = new byte[0x10000];
        rom.AsSpan().Fill(0x55); // so anything written where it shouldn't be shows
        Encoding.ASCII.GetBytes(PatchDataText.InternalId).CopyTo(rom, IdTextAt);

        Put(rom, 0x1000, "00002000");                           // the start-up pointer
        Put(rom, 0x1100, "00004000 0000401C 00004040 00005030 00005030");
        Put(rom, 0x2000, "000B 0009");                          // the start-up function: rts, nop
        Put(rom, 0x3002, "2FE6 2FD6 2FC6 E500 E601");           // the start of the block write function
        Put(rom, RestOfBlockWriteAt, RestOfBlockWrite);
        Put(rom, 0x4000, "0005 0003 00005100 00005110 00005000 04000000 3F000000 C1A00000");
        Put(rom, 0x401C, "0005 0003 00005100 00005110 00005010 04000000 3F000000 C1A00000");
        Put(rom, 0x4040, "0006 0800 00005120 00005020 3A000000 00000000");
        Put(rom, 0x5000, "01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F");
        Put(rom, 0x5010, "11 12 13 14 15 16 17 18 19 1A 1B 1C 1D 1E 1F");
        Put(rom, 0x5020, "0101 0202 0303 0404 0505 0606");
        Put(rom, 0x5030, "44480000");                           // 800 as a float
        Put(rom, 0x5100, "01 02 03 04 05 06 07 08");            // the axes
        rom.AsSpan(0x8002, 0x3FFE).Fill(0xFF);                  // the free ROM
        return rom;
    }

    public static void Put(byte[] rom, int address, string hex) =>
        Convert.FromHexString(hex.Replace(" ", "")).CopyTo(rom, address);

    public static string Definition { get; } = $$"""
        {
          "formatVersion": 1,
          "roms": [
            {
              "romId": { "xmlId": "MADEUP01", "internalIdAddress": "{{IdTextAt:X}}", "internalIdString": "MADEUP01", "ecuId": "0102030405", "make": "Made", "model": "Up", "year": "00", "memModel": "SH7055" },
              "tables": [
                {{Table(Timing, "uint8", 5, 3, 0x5000)}},
                {{Table(TimingB, "uint8", 5, 3, 0x5010)}},
                {{Table(Fuel, "uint16", 1, 6, 0x5020)}},
                {{Table(Idle, "float", 1, 1, 0x5030)}}
              ]
            }
          ]
        }
        """;

    private static string Table(string name, string storage, int sizeX, int sizeY, int address) => $$"""
        {
          "type": "3D", "name": "{{name}}", "category": "Test", "storageType": "{{storage}}", "endian": "big",
          "sizeX": {{sizeX}}, "sizeY": {{sizeY}}, "storageAddress": "{{address:X}}",
          "scalings": [{ "units": "made up", "expression": "x", "toByte": "x", "format": "0", "fineIncrement": 1, "coarseIncrement": 2 }],
          "tables": [{{Axis("X Axis")}}, {{Axis("Y Axis")}}]
        }
        """;

    private static string Axis(string type) => $$"""
        { "type": "{{type}}", "name": "{{type}}", "storageType": "uint8", "endian": "big", "storageAddress": "5100",
          "scalings": [{ "units": "made up", "expression": "x", "toByte": "x", "format": "0", "fineIncrement": 1, "coarseIncrement": 2 }] }
        """;
}
