using RomTrace.PatchRecord;

namespace RomTrace.PatchMaker;

/// <summary>
/// Turns a data file's text into numbers, and checks that they make sense together. Whether they
/// fit the ROM is checked later, against the ROM itself.
/// </summary>
internal static class PatchDataChecks
{
    private const int RomIdBytes = 5;

    // The ECU's read and write commands only reach RAM here.
    private const long RamStart = 0xFFFF0000;
    private const long RamEnd = 0x1_0000_0000;

    // More cells than any table has. It keeps the sums below far from wrapping round.
    private const int MostCellsOneWay = 1024;

    // Far more than a real file has. They keep a wrong file from holding up the page.
    private const int MostTables = 200;
    private const int MostPointers = 16;

    /// <exception cref="FormatException">something is wrong; the message follows the file's name and says what</exception>
    public static PatchData Check(PatchDataFile file, string internalId)
    {
        if (file.InternalId != internalId)
        {
            throw new FormatException($"it says it's for the ROM \"{file.InternalId}\".");
        }

        var data = new PatchData(
            file.InternalId,
            ReadRomId(file.RomId),
            file.Processor,
            ReadPointer(file.StartUpPointer, "the start-up pointer"),
            ReadBytes(file.BlockWrite, "the block write function"),
            ReadRange(file.FreeRam, "the free RAM"),
            ReadRange(file.FreeRom, "the free ROM"),
            ReadTables(file.Tables),
            ReadToCheck(file.ToCheck));

        if (data.FreeRam.Start < RamStart || data.FreeRam.End > RamEnd)
        {
            throw new FormatException("the free RAM isn't between FFFF0000 and FFFFFFFF.");
        }
        CheckNames(data.Tables);
        NamedRange.CheckNoneOverlap(AllRanges(data));
        return data;
    }

    /// <summary>
    /// Every part of the ROM the file names, each with what it is.
    /// </summary>
    public static List<NamedRange> AllRanges(PatchData data)
    {
        // The jump into the new block write function is written in whole groups of 4 bytes, so
        // none of those may hold anything else.
        long blockWriteStart = data.BlockWrite.Address / 4 * 4;
        long blockWriteEnd = (data.BlockWrite.End + 3) / 4 * 4;

        var ranges = new List<NamedRange>
        {
            NamedRange.OfPointer("the start-up pointer", data.StartUpPointer.Address),
            new("the block write function", blockWriteStart, blockWriteEnd),
            NamedRange.Of("the free ROM", data.FreeRom),
        };
        foreach (PatchableTable table in data.Tables)
        {
            ranges.Add(new NamedRange($"the cells of \"{table.Name}\"", table.Cells, (long)table.Cells + table.Length));
            foreach (TablePointer pointer in table.Pointers)
            {
                ranges.Add(NamedRange.OfPointer($"a pointer of \"{table.Name}\"", pointer.Address));
            }
        }
        return ranges;
    }

    private static string ReadRomId(string text)
    {
        byte[] bytes = ReadHexBytes(text, "the ROM ID");
        if (bytes.Length != RomIdBytes)
        {
            throw new FormatException($"the ROM ID isn't {RomIdBytes} bytes.");
        }
        return Convert.ToHexString(bytes);
    }

    private static uint ReadNumber(string text, string what) =>
        HexText.Read(text) ?? throw new FormatException($"{what} has \"{text}\", which isn't a hex number of up to 8 digits.");

    private static byte[] ReadHexBytes(string text, string what)
    {
        try
        {
            return Convert.FromHexString(text);
        }
        catch (FormatException)
        {
            throw new FormatException($"{what} has \"{text}\", which isn't bytes in hex.");
        }
    }

    private static ExpectedPointer ReadPointer(PointerInFile pointer, string what)
    {
        uint address = ReadNumber(pointer.Address, what);
        CheckOnMultipleOf4(address, what);
        return new ExpectedPointer(address, ReadNumber(pointer.Holds, what));
    }

    private static void CheckOnMultipleOf4(uint address, string what)
    {
        if (address % 4 != 0)
        {
            throw new FormatException($"{what} is at {HexText.Show(address)}, which isn't a multiple of 4.");
        }
    }

    private static ExpectedBytes ReadBytes(PointerInFile bytes, string what)
    {
        byte[] holds = ReadHexBytes(bytes.Holds, what);
        if (holds.Length == 0)
        {
            throw new FormatException($"{what} has no bytes.");
        }
        return new ExpectedBytes(ReadNumber(bytes.Address, what), holds);
    }

    private static MemoryRange ReadRange(RangeInFile range, string what)
    {
        var read = new MemoryRange(ReadNumber(range.Start, what), ReadNumber(range.Length, what));
        if (read.Length == 0)
        {
            throw new FormatException($"{what} has no bytes.");
        }
        return read;
    }

    private static List<PatchableTable> ReadTables(List<TableInFile> tables)
    {
        if (tables.Count == 0)
        {
            throw new FormatException("it has no tables.");
        }
        if (tables.Count > MostTables)
        {
            throw new FormatException($"it has {tables.Count} tables; it can have up to {MostTables}.");
        }

        var read = new List<PatchableTable>();
        foreach (TableInFile? table in tables)
        {
            if (table is null)
            {
                throw new FormatException("one of its tables is empty.");
            }
            read.Add(ReadTable(table));
        }
        return read;
    }

    private static List<string> ReadToCheck(List<string>? toCheck)
    {
        if (toCheck is null)
        {
            return [];
        }
        // The user would be told that something is to be checked, but not what.
        if (toCheck.Any(string.IsNullOrWhiteSpace))
        {
            throw new FormatException("one of the things to check in it is empty.");
        }
        return toCheck;
    }

    private static PatchableTable ReadTable(TableInFile table)
    {
        if (string.IsNullOrWhiteSpace(table.Name))
        {
            throw new FormatException("one of its tables has no name.");
        }

        string what = $"\"{table.Name}\"";
        if (table.ValueSize is not (1 or 2 or 4))
        {
            throw new FormatException($"{what} has values of {table.ValueSize} bytes; they can be 1, 2 or 4.");
        }
        if (table.Across is < 1 or > MostCellsOneWay || table.Down is < 1 or > MostCellsOneWay)
        {
            throw new FormatException($"{what} is {table.Across} across and {table.Down} down; each can be 1 to {MostCellsOneWay}.");
        }

        uint cells = ReadNumber(table.Cells, what);
        // The ECU can't read a 2 or 4 byte value from in between.
        if (cells % table.ValueSize != 0)
        {
            throw new FormatException($"{what} has its cells at {HexText.Show(cells)}, which isn't a multiple of {table.ValueSize}.");
        }

        return new PatchableTable(table.Name, table.Group, table.Picked, table.GoesWith ?? [], cells,
            table.Across, table.Down, (byte)table.ValueSize, ReadTablePointers(table.Pointers, what));
    }

    private static List<TablePointer> ReadTablePointers(List<TablePointerInFile> pointers, string what)
    {
        if (pointers.Count == 0)
        {
            throw new FormatException($"{what} has no pointers.");
        }
        if (pointers.Count > MostPointers)
        {
            throw new FormatException($"{what} has {pointers.Count} pointers; it can have up to {MostPointers}.");
        }

        var read = new List<TablePointer>();
        foreach (TablePointerInFile? pointer in pointers)
        {
            if (pointer is null)
            {
                throw new FormatException($"{what} has an empty pointer.");
            }
            uint address = ReadNumber(pointer.Address, what);
            CheckOnMultipleOf4(address, $"a pointer of {what}");
            read.Add(new TablePointer(address, ReadNumber(pointer.Holds, what), ReadKind(pointer.Kind, what)));
        }
        return read;
    }

    private static TablePointerKind ReadKind(string kind, string what) => kind switch
    {
        "oneAxis" => TablePointerKind.OneAxis,
        "twoAxis" => TablePointerKind.TwoAxis,
        "value" => TablePointerKind.Value,
        _ => throw new FormatException($"{what} has a pointer of the kind \"{kind}\"; it can be oneAxis, twoAxis or value."),
    };

    private static void CheckNames(IReadOnlyList<PatchableTable> tables)
    {
        var names = new HashSet<string>();
        foreach (PatchableTable table in tables)
        {
            if (!names.Add(table.Name))
            {
                throw new FormatException($"it has two tables called \"{table.Name}\".");
            }
        }
        foreach (PatchableTable table in tables)
        {
            foreach (string other in table.GoesWith)
            {
                if (other is null || !names.Contains(other))
                {
                    throw new FormatException($"\"{table.Name}\" goes with \"{other}\", which isn't in the file.");
                }
            }
        }
    }
}
