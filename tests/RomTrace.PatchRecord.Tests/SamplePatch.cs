using System.Buffers.Binary;

namespace RomTrace.PatchRecord.Tests;

/// <summary>
/// A made-up patch, and a made-up 4 KB ROM with its record in it.
/// </summary>
internal static class SamplePatch
{
    public const int RomSize = 0x1000;
    public const int RecordAt = 0x800;
    public const uint RamStart = 0xFFFF8000;

    // 15 one-byte cells, which take 16 bytes in RAM, then 4 two-byte ones.
    public static readonly PatchedTable FirstTable = new(0x100, RamStart + 16, 15, 1);
    public static readonly PatchedTable SecondTable = new(0x200, RamStart + 32, 8, 2);

    public static readonly ChangedPointer FirstPointer = new(0x300, 0x100, RamStart + 16);
    public static readonly ChangedPointer SecondPointer = new(0x304, 0x200, RamStart + 32);

    public static readonly RomPatch Patch = new(
        RomId: "01A2030405",
        PatchNumber: 0xCAFE1234,
        Ram: new MemoryRange(RamStart, 40),
        RomSpace: new MemoryRange(RecordAt, 0x100),
        Tables: [FirstTable, SecondTable],
        Pointers: [FirstPointer, SecondPointer]);

    /// <summary>
    /// A ROM with this patch's record. Its pointers hold what the sample patch put there.
    /// </summary>
    public static byte[] RomWith(RomPatch patch) => RomWith(PatchRecordWriter.Write(patch));

    public static byte[] RomWith(byte[] record, int recordAt = RecordAt)
    {
        var rom = new byte[RomSize];
        foreach (ChangedPointer pointer in Patch.Pointers)
        {
            BinaryPrimitives.WriteUInt32BigEndian(rom.AsSpan((int)pointer.Address), pointer.Now);
        }
        record.CopyTo(rom, recordAt);
        return rom;
    }

    /// <summary>
    /// Puts the right hash at the end of a record that was changed by hand, so a test reaches
    /// the checks that come after the hash.
    /// </summary>
    public static byte[] WithRightHash(byte[] record)
    {
        RecordLayout.HashOf(record.AsSpan(0, record.Length - RecordLayout.HashSize)).CopyTo(record, record.Length - RecordLayout.HashSize);
        return record;
    }
}
