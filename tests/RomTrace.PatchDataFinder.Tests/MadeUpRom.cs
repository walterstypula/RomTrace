using System.Buffers.Binary;
using System.Text;

namespace RomTrace.PatchDataFinder.Tests;

/// <summary>
/// A small made-up ROM with everything the finder looks for, and its definition.
/// </summary>
internal static class MadeUpRom
{
    public const string InternalId = "MADEUP01";
    public const string RomId = "0102030405";

    public const int Size = 0x10000;
    public const int StackAddressAt = 4;
    public const int IdTextAt = 0x2000;
    public const int RomIdAt = 0x2010;

    public const int TimingAt = 0x3000;       // 5 by 3, one byte each
    public const int FuelingAt = 0x3040;      // 4 by 3, one byte each
    public const int FailsafeAt = 0x3080;     // the same size
    public const int MafAt = 0x30C0;          // 6 floats
    public const int InjectorFlowAt = 0x3100; // 1 float
    public const int FuelCutAt = 0x3140;      // 4 of two bytes each; it must never be offered
    public const int AxesAt = 0x3200;         // any numbers: nothing here reads them

    public const int TimingPointerAt = 0x4000;
    public const int FuelingPointerAt = 0x4004;
    public const int FailsafePointerAt = 0x4008;
    public const int MafPointerAt = 0x400C;
    public const int InjectorFlowPointerAt = 0x4010;
    public const int FuelCutPointerAt = 0x4014;
    public const int StartUpPointerAt = 0x4018;

    /// <summary>
    /// Where a test can put a pointer of its own.
    /// </summary>
    public const int SpareAt = 0x4020;

    public const int TimingDescriptionAt = 0x4100;
    public const int FuelingDescriptionAt = 0x4120;
    public const int FailsafeDescriptionAt = 0x4140;
    public const int MafDescriptionAt = 0x4160;
    public const int FuelCutDescriptionAt = 0x4180;

    public const int StartUpFunctionAt = 0x5010;
    public const int BlockWriteAt = 0x5102;

    // Clears FFFF6000 to FFFF7FFF, 4 bytes at a time.
    private const string StartUpFunction =
        "2FE6" + // mov.l R14,@-R15
        "EE00" + // mov #0,R14
        "D307" + // mov.l @(5034),R3    where to start
        "2FD6" + // mov.l R13,@-R15
        "2FC6" + // mov.l R12,@-R15
        "2FB6" + // mov.l R11,@-R15
        "4F22" + // sts.l PR,@-R15
        "D206" + // mov.l @(5038),R2    how many times
        "23E2" + // mov.l R14,@R3       the loop
        "7304" + // add #4,R3
        "4210" + // dt R2
        "8BFB" + // bf the loop
        "4F26" + // lds.l @R15+,PR
        "6BF6" + // mov.l @R15+,R11
        "6CF6" + // mov.l @R15+,R12
        "6DF6" + // mov.l @R15+,R13
        "000B" + // rts
        "6EF6" + // mov.l @R15+,R14     runs before the rts goes
        "FFFF6000" +
        "00000800";

    // Copies 8 bytes from FFFF7000 to FFFF7100.
    private const string BlockWriteFunction =
        "E300" + // mov #0,R3
        "2FE6" + // mov.l R14,@-R15
        "2FD6" + // mov.l R13,@-R15
        "2FC6" + // mov.l R12,@-R15
        "2FB6" + // mov.l R11,@-R15
        "2FA6" + // mov.l R10,@-R15
        "EB03" + // mov #3,R11
        "D207" + // mov.l @(5130),R2    where to copy from
        "D408" + // mov.l @(5134),R4    where to
        "E508" + // mov #8,R5           how many bytes
        "6124" + // mov.b @R2+,R1       the loop
        "2410" + // mov.b R1,@R4
        "7401" + // add #1,R4
        "4510" + // dt R5
        "8BFA" + // bf the loop
        "6AF6" + // mov.l @R15+,R10
        "6BF6" + // mov.l @R15+,R11
        "6CF6" + // mov.l @R15+,R12
        "6DF6" + // mov.l @R15+,R13
        "6EF6" + // mov.l @R15+,R14
        "000B" + // rts
        "E000" + // mov #0,R0           its answer; runs before the rts goes
        "0009" + // nop                 so the next is on a multiple of 4
        "FFFF7000" +
        "FFFF7100";

    public static byte[] Build()
    {
        var rom = new byte[Size];
        rom.AsSpan().Fill(0xFF); // empty flash memory is all FF
        Encoding.ASCII.GetBytes(InternalId).CopyTo(rom, IdTextAt);
        WriteHex(rom, RomIdAt, RomId);

        WriteNumber(rom, StackAddressAt, unchecked((int)0xFFFFBFA0));

        // The values and axes can be anything, as long as they aren't empty flash or an address.
        rom.AsSpan(TimingAt, 0x300).Fill(0x40);

        WriteTwoAxisDescription(rom, TimingDescriptionAt, across: 5, down: 3, TimingAt);
        WriteTwoAxisDescription(rom, FuelingDescriptionAt, across: 4, down: 3, FuelingAt);
        WriteTwoAxisDescription(rom, FailsafeDescriptionAt, across: 4, down: 3, FailsafeAt);
        WriteOneAxisDescription(rom, MafDescriptionAt, count: 6, MafAt);
        WriteOneAxisDescription(rom, FuelCutDescriptionAt, count: 4, FuelCutAt);

        WriteNumber(rom, TimingPointerAt, TimingDescriptionAt);
        WriteNumber(rom, FuelingPointerAt, FuelingDescriptionAt);
        WriteNumber(rom, FailsafePointerAt, FailsafeDescriptionAt);
        WriteNumber(rom, MafPointerAt, MafDescriptionAt);
        WriteNumber(rom, InjectorFlowPointerAt, InjectorFlowAt);
        WriteNumber(rom, FuelCutPointerAt, FuelCutDescriptionAt);
        WriteNumber(rom, StartUpPointerAt, StartUpFunctionAt);

        WriteHex(rom, StartUpFunctionAt, StartUpFunction);
        WriteHex(rom, BlockWriteAt, BlockWriteFunction);
        return rom;
    }

    public static void WriteNumber(byte[] rom, int address, int number) =>
        BinaryPrimitives.WriteInt32BigEndian(rom.AsSpan(address), number);

    public static void WriteHex(byte[] rom, int address, string hex) =>
        Convert.FromHexString(hex).CopyTo(rom, address);

    // How many across and down, the two axes, the cells, then how the values are scaled (none).
    private static void WriteTwoAxisDescription(byte[] rom, int address, int across, int down, int cellsAt)
    {
        WriteNumber(rom, address, (across << 16) + down);
        WriteNumber(rom, address + 4, AxesAt);
        WriteNumber(rom, address + 8, AxesAt + 0x40);
        WriteNumber(rom, address + 12, cellsAt);
        rom.AsSpan(address + 16, 12).Clear();
    }

    // How many cells, the axis, the cells, then how the values are scaled (none).
    private static void WriteOneAxisDescription(byte[] rom, int address, int count, int cellsAt)
    {
        WriteNumber(rom, address, count << 16);
        WriteNumber(rom, address + 4, AxesAt);
        WriteNumber(rom, address + 8, cellsAt);
        rom.AsSpan(address + 12, 8).Clear();
    }

    /// <param name="memModel">the processor, which says whether the ECU is a 32-bit one</param>
    public static string Definition(string memModel = "SH7058") => $$"""
        {
          "formatVersion": 1,
          "roms": [
            {
              "romId": { "xmlId": "{{InternalId}}", "internalIdAddress": "{{IdTextAt:X}}", "internalIdString": "{{InternalId}}", "ecuId": "{{RomId}}", "memModel": "{{memModel}}", "fileSize": "{{Size / 1024}}kb" },
              "tables": [
                {{Table("3D", "Base Timing", "uint8", "\"sizeX\": 5, \"sizeY\": 3", TimingAt)}},
                {{Table("3D", "Primary Open Loop Fueling", "uint8", "\"sizeX\": 4, \"sizeY\": 3", FuelingAt)}},
                {{Table("3D", "Primary Open Loop Fueling (Failsafe)", "uint8", "\"sizeX\": 4, \"sizeY\": 3", FailsafeAt)}},
                {{Table("2D", "MAF Sensor Scaling", "float", "\"sizeY\": 6", MafAt)}},
                {{Table("2D", "Injector Flow Scaling", "float", "\"sizeY\": 1", InjectorFlowAt)}},
                {{Table("2D", "Boost Limit (Fuel Cut)", "uint16", "\"sizeY\": 4", FuelCutAt)}}
              ]
            }
          ]
        }
        """;

    private static string Table(string type, string name, string storageType, string size, int address) =>
        $$"""
        { "type": "{{type}}", "name": "{{name}}", "category": "Made up", "storageType": "{{storageType}}", "endian": "big", {{size}}, "storageAddress": "{{address:X}}",
          "scalings": [{ "units": "x", "expression": "x", "toByte": "x", "format": "0.0", "fineIncrement": 1, "coarseIncrement": 2 }] }
        """;
}
