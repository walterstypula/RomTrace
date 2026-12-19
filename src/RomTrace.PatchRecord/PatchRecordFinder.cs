using System.Buffers.Binary;

namespace RomTrace.PatchRecord;

public enum PatchRecordStatus
{
    None,           // the ROM has no record, so no patch
    Ok,
    Damaged,        // there's a record, but something in it is wrong
    NewerVersion,   // a whole record, from a newer version than this code reads
    MoreThanOne,    // no telling which is the right one
}

/// <summary>
/// What was found when looking for a patch's record in a ROM.
/// </summary>
/// <param name="Patch">what the record says, or null unless the status is Ok</param>
/// <param name="Address">where the record is in the ROM (the first one, if there are more), or null if there's none</param>
/// <param name="Problem">why there's no patch to use, as a sentence, or "" if the status is Ok</param>
public sealed record FoundPatchRecord(PatchRecordStatus Status, RomPatch? Patch, int? Address, string Problem);

/// <summary>
/// Finds and reads the record a patch left in a ROM.
/// </summary>
/// <remarks>
/// The ROM can be any file at all, so every number in a record is checked before it's used, and
/// addresses are added up as longs, which a 4-byte number can't overflow.
/// </remarks>
public static class PatchRecordFinder
{
    // Only the last 3 bytes of an address are sent to the ECU, which takes the first as FF. RAM
    // anywhere lower could not be reached: something else would be read or written instead.
    private const uint LowestRamAddress = 0xFF000000;

    // More than a patch could find free in any of these ECUs, so a record that says so is wrong.
    private const uint MostRam = 64 * 1024;

    public static FoundPatchRecord Find(ReadOnlySpan<byte> rom)
    {
        int first = FindText(rom, from: 0);
        if (first < 0)
        {
            return new FoundPatchRecord(PatchRecordStatus.None, null, null, "This ROM has no RomTrace patch.");
        }

        // Looked for before anything in the first is read. A file full of records would be slow
        // to get through if each one's hash was worked out.
        if (FindText(rom, from: first + RecordLayout.Step) >= 0)
        {
            return new FoundPatchRecord(PatchRecordStatus.MoreThanOne, null, first,
                "This ROM has more than one RomTrace patch record, so RomTrace can't tell which one is right.");
        }
        return Read(rom, first);
    }

    // Where the next record's text is, or -1 if there isn't one.
    private static int FindText(ReadOnlySpan<byte> rom, int from)
    {
        ReadOnlySpan<byte> text = RecordLayout.Text;
        for (int at = from; at <= rom.Length - text.Length; at += RecordLayout.Step)
        {
            if (rom.Slice(at, text.Length).SequenceEqual(text))
            {
                return at;
            }
        }
        return -1;
    }

    private static FoundPatchRecord Read(ReadOnlySpan<byte> rom, int address)
    {
        ReadOnlySpan<byte> restOfRom = rom[address..];
        if (restOfRom.Length < RecordLayout.SmallestLength)
        {
            return Damaged(address, "it's cut off by the end of the ROM");
        }

        uint length = ReadUInt32(restOfRom, RecordLayout.LengthAt);
        if (length < RecordLayout.SmallestLength || length > restOfRom.Length)
        {
            return Damaged(address, "its length is wrong");
        }

        ReadOnlySpan<byte> record = restOfRom[..(int)length];
        ReadOnlySpan<byte> beforeHash = record[..^RecordLayout.HashSize];
        if (!record[^RecordLayout.HashSize..].SequenceEqual(RecordLayout.HashOf(beforeHash)))
        {
            return Damaged(address, "its contents have changed since it was written");
        }

        ushort version = ReadUInt16(record, RecordLayout.VersionAt);
        if (version > RomPatch.Version)
        {
            return new FoundPatchRecord(PatchRecordStatus.NewerVersion, null, address,
                $"This ROM's patch was made by a newer RomTrace (patch version {version}; this one knows version {RomPatch.Version}). Update RomTrace to use it.");
        }
        if (version != RomPatch.Version)
        {
            return Damaged(address, $"there's no patch version {version}");
        }

        // The length is checked against the smallest version 1 record first, as the count of
        // pointers is further on than the parts every version has.
        if (record.Length < RecordLayout.LengthFor(0, 0))
        {
            return Damaged(address, "its length is wrong");
        }
        int tableCount = ReadUInt16(record, RecordLayout.TableCountAt);
        int pointerCount = ReadUInt16(record, RecordLayout.PointerCountAt);
        if (record.Length != RecordLayout.LengthFor(tableCount, pointerCount))
        {
            return Damaged(address, "its length doesn't fit its number of tables and pointers");
        }

        RomPatch patch = ReadPatch(record, tableCount, pointerCount);
        string? problem = ProblemWithRanges(patch, rom.Length, address, record.Length)
            ?? ProblemWithTables(patch, rom.Length)
            ?? ProblemWithPointerPlaces(patch, rom.Length)
            ?? ProblemWithRomOverlaps(patch)
            ?? ProblemWithPointerValues(patch, rom);
        if (problem is not null)
        {
            return Damaged(address, problem);
        }
        return new FoundPatchRecord(PatchRecordStatus.Ok, patch, address, "");
    }

    private static FoundPatchRecord Damaged(int address, string why) =>
        new(PatchRecordStatus.Damaged, null, address, $"This ROM's patch record (at 0x{address:X}) is damaged: {why}.");

    private static RomPatch ReadPatch(ReadOnlySpan<byte> record, int tableCount, int pointerCount)
    {
        int at = RecordLayout.TablesAt;
        var tables = new List<PatchedTable>();
        for (int i = 0; i < tableCount; i++)
        {
            tables.Add(new PatchedTable(
                RomAddress: ReadUInt32(record, at),
                RamAddress: ReadUInt32(record, at + 4),
                Length: ReadUInt32(record, at + 8),
                ValueSize: record[at + 12]));
            at += RecordLayout.TableSize;
        }

        var pointers = new List<ChangedPointer>();
        for (int i = 0; i < pointerCount; i++)
        {
            pointers.Add(new ChangedPointer(
                Address: ReadUInt32(record, at),
                Before: ReadUInt32(record, at + 4),
                Now: ReadUInt32(record, at + 8)));
            at += RecordLayout.PointerSize;
        }

        return new RomPatch(
            RomId: Convert.ToHexString(record.Slice(RecordLayout.RomIdAt, 5)),
            PatchNumber: ReadUInt32(record, RecordLayout.PatchNumberAt),
            Ram: ReadRange(record, RecordLayout.RamAt),
            RomSpace: ReadRange(record, RecordLayout.RomSpaceAt),
            tables,
            pointers);
    }

    // What's wrong with the patch's RAM or ROM space, or null if nothing is.
    private static string? ProblemWithRanges(RomPatch patch, int romLength, int recordAddress, int recordLength)
    {
        if (patch.Ram.Start % 4 != 0 || patch.Ram.Length < PatchMarker.Size || patch.Ram.End > uint.MaxValue + 1L)
        {
            return "the RAM it says it uses doesn't make sense";
        }
        if (patch.Ram.Start < LowestRamAddress)
        {
            return $"the RAM it says it uses (at 0x{patch.Ram.Start:X}) can't be reached over SSM";
        }
        if (patch.Ram.Length > MostRam)
        {
            return "the RAM it says it uses is more than 64 KB";
        }
        if (patch.RomSpace.End > romLength)
        {
            return "the ROM space it says it uses goes past the end of the ROM";
        }
        if (patch.RomSpace.Start > recordAddress || patch.RomSpace.End < (long)recordAddress + recordLength)
        {
            return "the ROM space it says it uses doesn't hold the whole record";
        }
        return null;
    }

    // What's wrong with the first bad table, or null if they're all right.
    private static string? ProblemWithTables(RomPatch patch, int romLength)
    {
        foreach (PatchedTable table in patch.Tables)
        {
            string name = $"the table at 0x{table.RomAddress:X}";
            if (table.ValueSize is not (1 or 2 or 4) || table.Length == 0 || table.Length % table.ValueSize != 0)
            {
                return $"the size of {name} doesn't make sense";
            }
            if ((long)table.RomAddress + table.Length > romLength)
            {
                return $"{name} goes past the end of the ROM";
            }
            if (table.RamAddress % 4 != 0)
            {
                return $"the RAM copy of {name} doesn't start on a multiple of 4";
            }
            if (table.RamAddress < (long)patch.Ram.Start + PatchMarker.Size || table.RamAddress + table.LengthInRam > patch.Ram.End)
            {
                return $"the RAM copy of {name} is outside the patch's RAM";
            }
        }
        return ProblemWithRamOverlaps(patch.Tables);
    }

    // Which tables' copies overlap in RAM, or null if none do. They must be inside the patch's RAM.
    private static string? ProblemWithRamOverlaps(IReadOnlyList<PatchedTable> tables)
    {
        var copies = new List<NamedRange>();
        foreach (PatchedTable table in tables)
        {
            var range = new MemoryRange(table.RamAddress, (uint)table.LengthInRam);
            copies.Add(new NamedRange($"the RAM copy of the table at 0x{table.RomAddress:X}", range));
        }
        return FirstOverlap(copies);
    }

    // Taking the patch out empties its ROM space and puts the pointers back, so nothing else may
    // be in that space, and a pointer may not be part of anything else. The record is inside the
    // ROM space, so it needs no check of its own.
    // Two tables may not share cells either: each would have its own copy in RAM, and the two could
    // come to differ.
    private static string? ProblemWithRomOverlaps(RomPatch patch)
    {
        var parts = new List<NamedRange> { new("the ROM space the patch filled", patch.RomSpace) };
        foreach (PatchedTable table in patch.Tables)
        {
            parts.Add(new NamedRange($"the table at 0x{table.RomAddress:X}", new MemoryRange(table.RomAddress, table.Length)));
        }
        foreach (ChangedPointer pointer in patch.Pointers)
        {
            parts.Add(new NamedRange($"the pointer at 0x{pointer.Address:X}", new MemoryRange(pointer.Address, 4)));
        }
        return FirstOverlap(parts);
    }

    // Which two ranges overlap, as a reason, or null if none do. None may be empty.
    private static string? FirstOverlap(List<NamedRange> ranges)
    {
        // In order of where they start, if any overlap then two next to each other do. That
        // saves comparing every pair, which would be slow with the most a record can list.
        ranges.Sort((a, b) => a.Range.Start.CompareTo(b.Range.Start));
        for (int i = 1; i < ranges.Count; i++)
        {
            if (ranges[i - 1].Range.End > ranges[i].Range.Start)
            {
                return $"{ranges[i - 1].Name} and {ranges[i].Name} overlap";
            }
        }
        return null;
    }

    // Which pointer isn't inside the ROM, or null if they all are.
    private static string? ProblemWithPointerPlaces(RomPatch patch, int romLength)
    {
        foreach (ChangedPointer pointer in patch.Pointers)
        {
            if ((long)pointer.Address + 4 > romLength)
            {
                return $"the pointer at 0x{pointer.Address:X} is past the end of the ROM";
            }
        }
        return null;
    }

    // Which pointer doesn't hold what it should, or null if they all do. They must be inside the ROM.
    private static string? ProblemWithPointerValues(RomPatch patch, ReadOnlySpan<byte> rom)
    {
        foreach (ChangedPointer pointer in patch.Pointers)
        {
            if (ReadUInt32(rom, (int)pointer.Address) != pointer.Now)
            {
                return $"the pointer at 0x{pointer.Address:X} doesn't hold what the patch put there";
            }
        }
        return null;
    }

    private static MemoryRange ReadRange(ReadOnlySpan<byte> record, int at) =>
        new(ReadUInt32(record, at), ReadUInt32(record, at + 4));

    private static ushort ReadUInt16(ReadOnlySpan<byte> bytes, int at) =>
        BinaryPrimitives.ReadUInt16BigEndian(bytes[at..]);

    private static uint ReadUInt32(ReadOnlySpan<byte> bytes, int at) =>
        BinaryPrimitives.ReadUInt32BigEndian(bytes[at..]);

    // A range, and what to call it in a reason.
    private sealed record NamedRange(string Name, MemoryRange Range);
}
