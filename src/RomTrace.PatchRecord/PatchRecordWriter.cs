using System.Buffers.Binary;

namespace RomTrace.PatchRecord;

/// <summary>
/// Makes the bytes of a patch's record.
/// </summary>
public static class PatchRecordWriter
{
    // For code in the ECU that goes through the tables itself.

    /// <summary>
    /// Where the number of tables is, in bytes from the record's start. It's 2 bytes.
    /// </summary>
    public const int TableCountAt = RecordLayout.TableCountAt;

    /// <summary>
    /// Where the list of tables is, in bytes from the record's start. Each table has 16 bytes:
    /// where it is in the ROM, where its copy is in RAM and its length (4 bytes each), then 4
    /// that the ECU doesn't need.
    /// </summary>
    public const int TablesAt = RecordLayout.TablesAt;

    /// <summary>
    /// The record's bytes, to be put in the ROM on a multiple of 4. Whether the patch fits a ROM
    /// isn't checked here: find the record in the finished ROM to check that.
    /// </summary>
    /// <exception cref="ArgumentException">the ROM ID isn't 5 bytes of hex, or there are too many tables or pointers to count</exception>
    public static byte[] Write(RomPatch patch)
    {
        if (patch.Tables.Count > ushort.MaxValue || patch.Pointers.Count > ushort.MaxValue)
        {
            throw new ArgumentException($"A record can't have more than {ushort.MaxValue} tables or pointers.", nameof(patch));
        }

        var record = new byte[RecordLayout.LengthFor(patch.Tables.Count, patch.Pointers.Count)];
        RecordLayout.Text.CopyTo(record);
        WriteUInt16(record, RecordLayout.VersionAt, RomPatch.Version);
        WriteUInt16(record, RecordLayout.TableCountAt, (ushort)patch.Tables.Count);
        WriteUInt32(record, RecordLayout.LengthAt, (uint)record.Length);
        RomPatch.RomIdBytes(patch.RomId).CopyTo(record, RecordLayout.RomIdAt);
        WriteUInt32(record, RecordLayout.PatchNumberAt, patch.PatchNumber);
        WriteRange(record, RecordLayout.RamAt, patch.Ram);
        WriteRange(record, RecordLayout.RomSpaceAt, patch.RomSpace);
        WriteUInt16(record, RecordLayout.PointerCountAt, (ushort)patch.Pointers.Count);

        int at = RecordLayout.TablesAt;
        foreach (PatchedTable table in patch.Tables)
        {
            WriteUInt32(record, at, table.RomAddress);
            WriteUInt32(record, at + 4, table.RamAddress);
            WriteUInt32(record, at + 8, table.Length);
            record[at + 12] = table.ValueSize;
            at += RecordLayout.TableSize;
        }
        foreach (ChangedPointer pointer in patch.Pointers)
        {
            WriteUInt32(record, at, pointer.Address);
            WriteUInt32(record, at + 4, pointer.Before);
            WriteUInt32(record, at + 8, pointer.Now);
            at += RecordLayout.PointerSize;
        }

        RecordLayout.HashOf(record.AsSpan(0, at)).CopyTo(record, at);
        return record;
    }

    private static void WriteRange(byte[] record, int at, MemoryRange range)
    {
        WriteUInt32(record, at, range.Start);
        WriteUInt32(record, at + 4, range.Length);
    }

    private static void WriteUInt16(byte[] record, int at, ushort value) =>
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(at), value);

    private static void WriteUInt32(byte[] record, int at, uint value) =>
        BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(at), value);
}
