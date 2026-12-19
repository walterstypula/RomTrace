using System.Buffers.Binary;

namespace RomTrace.PatchMaker;

/// <summary>
/// Checks that a ROM is what its data file says, before anything is changed. If one thing is
/// different, the rest of the file may be wrong for this ROM too, so nothing is made then.
/// </summary>
internal static class RomChecks
{
    /// <param name="rom">the ROM without a patch</param>
    /// <exception cref="PatchRefusedException">something is different; the message names it</exception>
    public static void Check(byte[] rom, PatchData data, IPatchProcessor processor)
    {
        try
        {
            string? why = processor.WhyNotReplaceable(data.BlockWrite);
            if (why is not null)
            {
                throw new FormatException($"the block write function {why}");
            }

            if (data.FreeRam.Start < processor.RamStart || data.FreeRam.End > processor.RamEnd)
            {
                throw new FormatException($"the free RAM isn't between {HexText.Show(processor.RamStart)} and {HexText.Show(processor.RamEnd - 1)}, where this processor has its RAM.");
            }

            // Where everything is comes first: nothing is read before it's known to be in the ROM.
            CheckPlaces(rom, data, processor);

            CheckPointer(rom, data.StartUpPointer.Address, data.StartUpPointer.Holds, "the start-up pointer");
            CheckBlockWrite(rom, data.BlockWrite);
            foreach (PatchableTable table in data.Tables)
            {
                foreach (TablePointer pointer in table.Pointers)
                {
                    CheckTablePointer(rom, table, pointer, processor);
                }
            }
            CheckFreeRom(rom, data);
        }
        catch (FormatException ex)
        {
            throw new PatchRefusedException($"The patch data file doesn't fit this ROM, so the patch can't be made: {ex.Message}");
        }
    }

    /// <summary>
    /// Checks that the patch a ROM has only changed what the data file names. The ROM may come
    /// from anyone, and its patch's record can name any place. What's in the places the file
    /// names is checked against the file, but nothing would notice a wrong byte anywhere else.
    /// </summary>
    /// <param name="rom">the ROM as it is, with or without a patch</param>
    /// <param name="clean">the same ROM without its patch, already checked against the data</param>
    /// <exception cref="PatchRefusedException">the patch changed something else</exception>
    public static void CheckOldPatch(byte[] rom, byte[] clean, PatchData data)
    {
        // With the places it may change made the same again, there should be no difference left.
        byte[] restored = [.. rom];
        foreach (NamedRange range in PlacesAPatchChanges(data))
        {
            int start = (int)range.Start;
            int length = (int)(range.End - range.Start);
            clean.AsSpan(start, length).CopyTo(restored.AsSpan(start));
        }

        int different = restored.AsSpan().CommonPrefixLength(clean);
        if (different < clean.Length)
        {
            throw new PatchRefusedException("This ROM has a patch that doesn't match its patch data file: it changed the ROM at " +
                $"{HexText.Show(different)}, which isn't in the file. To make a new one, take that patch out first.");
        }
    }

    private static List<NamedRange> PlacesAPatchChanges(PatchData data)
    {
        var places = new List<NamedRange>
        {
            NamedRange.Of("the free ROM", data.FreeRom),
            NamedRange.OfPointer("the start-up pointer", data.StartUpPointer.Address),
            new("the block write function", data.BlockWrite.Address, data.BlockWrite.End),
        };
        foreach (PatchableTable table in data.Tables)
        {
            foreach (TablePointer pointer in table.Pointers)
            {
                places.Add(NamedRange.OfPointer($"a pointer of \"{table.Name}\"", pointer.Address));
            }
        }
        return places;
    }

    private static void CheckPlaces(byte[] rom, PatchData data, IPatchProcessor processor)
    {
        List<NamedRange> ranges = PatchDataChecks.AllRanges(data);
        ranges.Add(FirstInstruction("the start-up function", data.StartUpPointer.Holds));
        ranges.Add(FirstInstruction("the rest of the block write function", data.BlockWrite.End));
        ranges.AddRange(Descriptions(data, processor));

        foreach (NamedRange range in ranges)
        {
            if (range.End > rom.Length)
            {
                throw new FormatException($"{range.Name} is at {HexText.Show(range.Start)}, past the end of the ROM.");
            }
        }
        NamedRange.CheckNoneOverlap(ranges);
    }

    // The patch calls this place, and the processor can't run code from an odd address.
    private static NamedRange FirstInstruction(string name, long address)
    {
        if (address % 2 != 0)
        {
            throw new FormatException($"{name} is at {HexText.Show(address)}, an odd address.");
        }
        return new NamedRange(name, address, address + 2);
    }

    // Two pointers can go to the same description, so each is only listed once.
    private static List<NamedRange> Descriptions(PatchData data, IPatchProcessor processor)
    {
        var listed = new HashSet<(uint Address, TablePointerKind Kind)>();
        var ranges = new List<NamedRange>();
        foreach (PatchableTable table in data.Tables)
        {
            foreach (TablePointer pointer in table.Pointers)
            {
                if (pointer.Kind != TablePointerKind.Value && listed.Add((pointer.Holds, pointer.Kind)))
                {
                    ranges.Add(new NamedRange($"the description of \"{table.Name}\"", pointer.Holds,
                        (long)pointer.Holds + processor.DescriptionLength(pointer.Kind)));
                }
            }
        }
        return ranges;
    }

    private static void CheckPointer(byte[] rom, uint address, uint expected, string what)
    {
        uint holds = BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan((int)address));
        if (holds != expected)
        {
            throw new FormatException($"{what} at {HexText.Show(address)} holds {holds:X8}, not {expected:X8}.");
        }
    }

    private static void CheckBlockWrite(byte[] rom, ExpectedBytes blockWrite)
    {
        byte[] holds = rom.AsSpan((int)blockWrite.Address, blockWrite.Holds.Length).ToArray();
        if (!holds.SequenceEqual(blockWrite.Holds))
        {
            throw new FormatException($"the block write function at {HexText.Show(blockWrite.Address)} has " +
                $"{Convert.ToHexString(holds)}, not {Convert.ToHexString(blockWrite.Holds)}.");
        }
    }

    private static void CheckTablePointer(byte[] rom, PatchableTable table, TablePointer pointer, IPatchProcessor processor)
    {
        CheckPointer(rom, pointer.Address, pointer.Holds, $"the pointer of \"{table.Name}\"");
        if (pointer.Kind == TablePointerKind.Value)
        {
            if (pointer.Holds != table.Cells)
            {
                throw new FormatException($"the pointer of \"{table.Name}\" at {HexText.Show(pointer.Address)} doesn't go to its cells.");
            }
            return;
        }

        if (pointer.Holds % 4 != 0)
        {
            throw new FormatException($"the description of \"{table.Name}\" is at {HexText.Show(pointer.Holds)}, which isn't a multiple of 4.");
        }
        byte[] description = rom.AsSpan((int)pointer.Holds, processor.DescriptionLength(pointer.Kind)).ToArray();
        string? why = processor.WhyNotItsDescription(description, pointer.Kind, table);
        if (why is not null)
        {
            throw new FormatException($"the description of \"{table.Name}\" at {HexText.Show(pointer.Holds)} {why}");
        }
    }

    private static void CheckFreeRom(byte[] rom, PatchData data)
    {
        for (long at = data.FreeRom.Start; at < data.FreeRom.End; at++)
        {
            if (rom[at] != PatchRemover.EmptyByte)
            {
                throw new FormatException($"the ROM isn't free at {HexText.Show(at)}: it holds {rom[at]:X2}, not FF.");
            }
        }
    }
}
