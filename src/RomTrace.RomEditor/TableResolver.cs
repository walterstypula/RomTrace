using System.Globalization;
using RomTrace.Core;

namespace RomTrace.RomEditor;

/// <summary>
/// The tables of one ROM, and the ones that couldn't be used, with why.
/// </summary>
public sealed record ResolvedTables(IReadOnlyList<TableDefinition> Tables, IReadOnlyList<string> LeftOut);

/// <summary>
/// A ROM made into one definition with no base, and the tables that were left out of it, each
/// as "Name: why".
/// </summary>
public sealed record FoldedDefinition(DefinitionRom Rom, IReadOnlyList<string> LeftOut);

/// <summary>
/// Works out a ROM's tables from its definition and the bases it builds on.
/// </summary>
/// <remarks>
/// A base (like "32BITBASE") describes tables in full but has no addresses. A ROM that builds
/// on it names the same tables and gives their addresses, and sometimes other changes like a
/// different size. So each of the ROM's tables is laid over the base's table of the same name:
/// what the ROM says wins, and the rest comes from the base. A base's table that the ROM never
/// gives an address for isn't in that ROM.
///
/// Names match ignoring capitals, but spaces count: "Target Boost" and "Target Boost " are
/// two different tables. Axes match by direction: a ROM's "Y Axis" is laid over the base's
/// "Y Axis" or "Static Y Axis".
/// </remarks>
public static class TableResolver
{
    /// <param name="chain">The ROM first, then the base it builds on, then that one's base, and so on.</param>
    /// <param name="fileLength">The .bin file's size. A table that would run past its end is left out.</param>
    public static ResolvedTables Resolve(IReadOnlyList<DefinitionRom> chain, int fileLength)
    {
        List<DefinitionTable> merged = MergeChain(chain);

        var tables = new List<TableDefinition>();
        var leftOut = new List<string>();
        foreach (DefinitionTable table in merged)
        {
            // No address means this ROM doesn't have the table. That's normal, not a problem.
            if (table.StorageAddress is null)
            {
                continue;
            }

            string name = table.Name ?? "(no name)";
            try
            {
                TableDefinition definition = Build(table);
                if (EndOf(definition) > fileLength)
                {
                    leftOut.Add($"{name}: it would run past the end of the file.");
                    continue;
                }
                tables.Add(definition);
            }
            catch (FormatException ex)
            {
                leftOut.Add($"{name}: {ex.Message}");
            }
        }

        return new ResolvedTables(tables, leftOut);
    }

    /// <summary>
    /// The ROM and its bases made into one definition with no base, for writing to a file of
    /// its own. It has only the tables this ROM has (the ones with an address) that RomTrace can
    /// use; the others are in <see cref="FoldedDefinition.LeftOut"/>, with why.
    /// </summary>
    /// <remarks>
    /// A table with a problem its definition's reader found is left out because the file can't
    /// carry the reason: written without it, the table would open from that file as if nothing
    /// were wrong. Any other table that couldn't be opened is left out too, so the file never
    /// holds something RomTrace can't open. A table that runs past the end of this ROM's .bin
    /// file is kept: that's about the .bin file, not the definition.
    /// </remarks>
    /// <param name="chain">The ROM first, then the base it builds on, then that one's base, and so on.</param>
    public static FoldedDefinition Fold(IReadOnlyList<DefinitionRom> chain)
    {
        var tables = new List<DefinitionTable>();
        var leftOut = new List<string>();
        foreach (DefinitionTable table in MergeChain(chain))
        {
            // No address means this ROM doesn't have the table, as when resolving.
            if (table.StorageAddress is null)
            {
                continue;
            }

            // Building it is only a check, the same one opening the ROM makes. Opening checks
            // only the first scaling's limits, but every scaling is written to the file.
            try
            {
                Build(table);
                ThrowIfANumberIsntFinite(table);
                tables.Add(table);
            }
            catch (FormatException ex)
            {
                leftOut.Add($"{table.Name ?? "(no name)"}: {ex.Message}");
            }
        }

        DefinitionRomId romId = chain[0].RomId ?? new DefinitionRomId();
        // The processor, the checksum code and the file size may come from a base. They're
        // copied in, so the folded ROM is still known as 16-bit or 32-bit, still names its
        // checksum code, and still warns about a .bin file of the wrong size. The ID is saved
        // trimmed, as it's the file's name too.
        romId = romId with
        {
            XmlId = romId.XmlId?.Trim(),
            MemModel = FirstGiven(chain, id => id.MemModel),
            ChecksumModule = FirstGiven(chain, id => id.ChecksumModule),
            FileSize = FirstGiven(chain, id => id.FileSize),
        };

        var rom = new DefinitionRom { Base = null, RomId = romId, Tables = tables };
        return new FoldedDefinition(rom, leftOut);
    }

    // The ROM's own value of one ID field, or failing that, the first base's that gives one.
    private static string? FirstGiven(IReadOnlyList<DefinitionRom> chain, Func<DefinitionRomId, string?> field)
    {
        foreach (DefinitionRom rom in chain)
        {
            if (rom.RomId is null)
            {
                continue;
            }
            string? value = field(rom.RomId);
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }
        return null;
    }

    /// <summary>
    /// Throws <see cref="FormatException"/> if any scaling of the table, or of one of its axes,
    /// has a limit or step that's infinity or NaN.
    /// </summary>
    /// <remarks>
    /// JSON has no way to write infinity or NaN, so such a table can't be saved. And a limit or
    /// step like that is no use to anyone.
    /// </remarks>
    private static void ThrowIfANumberIsntFinite(DefinitionTable table)
    {
        if (HasANumberThatIsntFinite(table))
        {
            throw new FormatException("one of its scalings has a limit or step that isn't a number RomTrace can use.");
        }
        foreach (DefinitionTable axis in table.Tables ?? [])
        {
            if (HasANumberThatIsntFinite(axis))
            {
                string axisName = axis.Name ?? axis.Type ?? "(no name)";
                throw new FormatException($"its axis \"{axisName}\": one of its scalings has a limit or step that isn't a number RomTrace can use.");
            }
        }
    }

    private static bool HasANumberThatIsntFinite(DefinitionTable table)
    {
        foreach (DefinitionScaling scaling in table.Scalings ?? [])
        {
            double?[] numbers = [scaling.Min, scaling.Max, scaling.FineIncrement, scaling.CoarseIncrement];
            foreach (double? number in numbers)
            {
                if (number is double value && !double.IsFinite(value))
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// Lays each ROM's tables over those of the base it builds on, starting from the last base.
    /// </summary>
    private static List<DefinitionTable> MergeChain(IReadOnlyList<DefinitionRom> chain)
    {
        var merged = new List<DefinitionTable>();
        var positionByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (int i = chain.Count - 1; i >= 0; i--)
        {
            foreach (DefinitionTable table in chain[i].Tables)
            {
                string name = table.Name ?? "";
                if (positionByName.TryGetValue(name, out int position))
                {
                    merged[position] = Merge(merged[position], table);
                }
                else
                {
                    positionByName[name] = merged.Count;
                    merged.Add(table);
                }
            }
        }

        return merged;
    }

    /// <summary>
    /// <paramref name="over"/>'s attributes, with <paramref name="under"/>'s for the ones it doesn't give.
    /// </summary>
    private static DefinitionTable Merge(DefinitionTable under, DefinitionTable over) => new()
    {
        Type = over.Type ?? under.Type,
        Name = over.Name ?? under.Name,
        Category = over.Category ?? under.Category,
        StorageType = over.StorageType ?? under.StorageType,
        Endian = over.Endian ?? under.Endian,
        SizeX = over.SizeX ?? under.SizeX,
        SizeY = over.SizeY ?? under.SizeY,
        Elements = over.Elements ?? under.Elements,
        LogParam = over.LogParam ?? under.LogParam,
        StorageAddress = over.StorageAddress ?? under.StorageAddress,
        Scalings = over.Scalings ?? under.Scalings,
        Description = over.Description ?? under.Description,
        Tables = MergeAxes(under.Tables, over.Tables),
        Data = over.Data ?? under.Data,
        States = over.States ?? under.States,

        // A problem anywhere in the chain is kept: a ROM's table that gives only an address
        // still can't be read with a base's layout that couldn't be read.
        Problem = over.Problem ?? under.Problem,
    };

    private static List<DefinitionTable>? MergeAxes(List<DefinitionTable>? under, List<DefinitionTable>? over)
    {
        if (over is null)
        {
            return under;
        }

        List<DefinitionTable> axes = under is null ? [] : [.. under];
        foreach (DefinitionTable axis in over)
        {
            int position = axes.FindIndex(a => Direction(a.Type) == Direction(axis.Type));
            if (position >= 0)
            {
                axes[position] = Merge(axes[position], axis);
            }
            else
            {
                axes.Add(axis);
            }
        }
        return axes;
    }

    // 'X' for "X Axis" and "Static X Axis", 'Y' for the Y ones, and ' ' for anything else.
    private static char Direction(string? type)
    {
        if (type is null)
        {
            return ' ';
        }
        if (type.Contains("X Axis", StringComparison.OrdinalIgnoreCase))
        {
            return 'X';
        }
        if (type.Contains("Y Axis", StringComparison.OrdinalIgnoreCase))
        {
            return 'Y';
        }
        return ' ';
    }

    /// <summary>
    /// Turns a merged table into one that's ready to read. Throws <see cref="FormatException"/>
    /// if something about it doesn't make sense.
    /// </summary>
    private static TableDefinition Build(DefinitionTable table)
    {
        ThrowIfItHasAProblem(table);

        string name = table.Name ?? throw new FormatException("it has no name.");
        string category = string.IsNullOrWhiteSpace(table.Category) ? "Other" : table.Category;
        int address = ParseHex(table.StorageAddress);

        switch (table.Type?.Trim().ToUpperInvariant())
        {
            case "3D":
            {
                int sizeX = table.SizeX ?? throw new FormatException("a 3D table needs sizex.");
                int sizeY = table.SizeY ?? throw new FormatException("a 3D table needs sizey.");
                CheckSize(sizeX);
                CheckSize(sizeY);
                return new TableDefinition
                {
                    Name = name,
                    Category = category,
                    Kind = TableKind.Table3D,
                    Description = table.Description ?? "",
                    LogParam = table.LogParam,
                    SizeX = sizeX,
                    SizeY = sizeY,
                    Cells = Values(table, address, sizeX * sizeY),
                    XAxis = BuildAxis(table.Tables?.FirstOrDefault(a => Direction(a.Type) == 'X'), sizeX),
                    YAxis = BuildAxis(table.Tables?.FirstOrDefault(a => Direction(a.Type) == 'Y'), sizeY),
                };
            }

            case "2D":
            {
                // A 2D table's length is its sizey (or sizex). It's always shown as a row, with its
                // axis across the top, whichever way the definition says the axis goes: a row fits
                // the page better than a long column.
                int count = table.SizeY ?? table.SizeX ?? 1;
                CheckSize(count);
                DefinitionTable? axisTable = table.Tables?.FirstOrDefault(a => Direction(a.Type) != ' ');
                Axis? axis = BuildAxis(axisTable, count);
                return new TableDefinition
                {
                    Name = name,
                    Category = category,
                    Kind = TableKind.Table2D,
                    Description = table.Description ?? "",
                    LogParam = table.LogParam,
                    SizeX = count,
                    SizeY = 1,
                    Cells = Values(table, address, count),
                    XAxis = axis,
                };
            }

            case "1D":
            {
                // RomRaider writes a single value as a 1D table, shown here as a 2D table of one
                // value. This is checked after merging, as a ROM can add sizes to its base's table
                // or change its type: a 1D table that ends up with more values, an axis or switch
                // states could only be shown by guessing, and a wrong guess would save the wrong
                // bytes.
                if (table.SizeX is not null)
                {
                    CheckSize(table.SizeX.Value);
                }
                if (table.SizeY is not null)
                {
                    CheckSize(table.SizeY.Value);
                }
                bool cantShow = (table.SizeX is not null && table.SizeX != 1)
                    || (table.SizeY is not null && table.SizeY != 1)
                    || table.Tables is { Count: > 0 }
                    || table.States is { Count: > 0 };
                if (cantShow)
                {
                    throw new FormatException(
                        "it's a 1D table with more than one value, an axis or switch states, which RomTrace can't show yet.");
                }
                return new TableDefinition
                {
                    Name = name,
                    Category = category,
                    Kind = TableKind.Table2D,
                    Description = table.Description ?? "",
                    LogParam = table.LogParam,
                    SizeX = 1,
                    SizeY = 1,
                    Cells = Values(table, address, 1),
                };
            }

            case "SWITCH":
            {
                List<SwitchState> states = (table.States ?? [])
                    .Select(state => new SwitchState(state.Name ?? "", ParseBytes(state.Data)))
                    .ToList();
                // A state's data can be longer than the sizey the definition gives. Count every
                // byte a state can write, so the table is checked against the end of the file,
                // and changing it marks it as modified.
                int longestState = states.Count > 0 ? states.Max(state => state.Data.Length) : 0;
                int size = Math.Max(table.SizeY ?? 0, longestState);

                // But a checksum table's size says how many checksums it holds, and saving
                // rewrites every one of them. Going past the size it's given would rewrite
                // whatever bytes come after the table, so that size is kept.
                if (TableDefinition.IsChecksumName(name) && table.SizeY is not null)
                {
                    size = table.SizeY.Value;
                }
                CheckSize(size);
                return new TableDefinition
                {
                    Name = name,
                    Category = category,
                    Kind = TableKind.Switch,
                    Description = table.Description ?? "",
                    SwitchAddress = address,
                    SwitchSize = size,
                    States = states,
                };
            }

            default:
                throw new FormatException($"RomTrace can't show a table of type \"{table.Type}\".");
        }
    }

    /// <summary>
    /// Throws <see cref="FormatException"/> with the reason if the definition's reader said the
    /// table, or one of its axes, can't be used.
    /// </summary>
    private static void ThrowIfItHasAProblem(DefinitionTable table)
    {
        if (table.Problem is not null)
        {
            throw new FormatException(table.Problem);
        }

        // Every axis is checked, even one that isn't read from the ROM (a static axis, or one
        // with no address): the definition can't be trusted there, so the table is left out
        // rather than guessed at.
        foreach (DefinitionTable axis in table.Tables ?? [])
        {
            if (axis.Problem is not null)
            {
                // An axis a ROM only gives an address for may have no name of its own.
                string axisName = axis.Name ?? axis.Type ?? "(no name)";
                throw new FormatException($"its axis \"{axisName}\": {axis.Problem}");
            }
        }
    }

    private static Axis? BuildAxis(DefinitionTable? axis, int size)
    {
        if (axis is null)
        {
            return null;
        }

        string name = axis.Name ?? "";

        // A static axis has its labels in the definition, not numbers in the ROM. Only its
        // units are used, so its formulas don't matter, even ones that can't be read. (A
        // problem its definition's reader found still leaves the table out, before this.)
        if (axis.Type?.StartsWith("Static", StringComparison.OrdinalIgnoreCase) == true)
        {
            string units = axis.Scalings?.FirstOrDefault()?.Units ?? "";

            // Labels past the table's size aren't part of the table, so they're left out.
            List<string> labels = (axis.Data ?? []).Take(size).ToList();
            return new Axis(name, axis.LogParam, units, Values: null, Labels: labels);
        }

        // An axis the ROM doesn't give an address for can't be read; the table is shown without it.
        if (axis.StorageAddress is null)
        {
            return null;
        }

        // An axis's own count of values ("elements") must match the table's size. If it doesn't,
        // it isn't clear which is right, and reading by the wrong one would show (and change)
        // the wrong bytes. So the table is left out rather than guessed at.
        if (axis.Elements is not null && axis.Elements != size)
        {
            throw new FormatException($"its axis \"{name}\" has {axis.Elements} values, but the table has {size} that way.");
        }

        StoredValues values = Values(axis, ParseHex(axis.StorageAddress), size);
        return new Axis(name, axis.LogParam, values.Scaling.Units, values, Labels: null);
    }

    private static StoredValues Values(DefinitionTable table, int address, int count) =>
        new(address, count, StorageType.Parse(table.StorageType, table.Endian), ScalingOf(table));

    /// <summary>
    /// The table's first scaling. (A few definitions have more than one, like metric and standard.)
    /// </summary>
    private static Scaling ScalingOf(DefinitionTable table)
    {
        DefinitionScaling? scaling = table.Scalings?.FirstOrDefault();
        if (scaling is null)
        {
            return Scaling.Raw;
        }

        string expression = string.IsNullOrWhiteSpace(scaling.Expression) ? "x" : scaling.Expression;
        string? toByte = string.IsNullOrWhiteSpace(scaling.ToByte) ? null : scaling.ToByte;

        // Try each formula once now. One that can't be read leaves the table out, with the reason,
        // instead of failing every time the table is shown.
        CheckFormula(expression);
        if (toByte is not null)
        {
            CheckFormula(toByte);
        }
        CheckLimits(scaling.Min, scaling.Max);

        return new Scaling(
            Units: scaling.Units ?? "",
            Expression: expression,
            ToByte: toByte,
            Format: string.IsNullOrWhiteSpace(scaling.Format) ? "0.###" : scaling.Format,
            FineIncrement: scaling.FineIncrement ?? 1,
            CoarseIncrement: scaling.CoarseIncrement ?? 10,
            Min: scaling.Min,
            Max: scaling.Max);
    }

    // A min above the max leaves no value that could be set, and a limit that isn't a number (or
    // is infinity) can't be kept to, so the definition must be wrong. The table is left out,
    // with the reason, rather than guess which limit is meant.
    private static void CheckLimits(double? min, double? max)
    {
        if (min is double minimum && !double.IsFinite(minimum))
        {
            throw new FormatException(string.Create(CultureInfo.InvariantCulture,
                $"its scaling's min ({minimum}) isn't a number RomTrace can keep to."));
        }
        if (max is double maximum && !double.IsFinite(maximum))
        {
            throw new FormatException(string.Create(CultureInfo.InvariantCulture,
                $"its scaling's max ({maximum}) isn't a number RomTrace can keep to."));
        }
        if (min is double smallest && max is double largest && smallest > largest)
        {
            throw new FormatException(string.Create(CultureInfo.InvariantCulture,
                $"its scaling's min ({smallest}) is more than its max ({largest})."));
        }
    }

    // Throws FormatException if the formula can't be worked out. The answer itself doesn't matter.
    private static void CheckFormula(string formula)
    {
        ExpressionEvaluator.Evaluate(formula, 1);
    }

    // Just past the table's last byte, cells, axes or switch. It's a long, so an address near
    // the top of the int range can't wrap round and pass as inside the file.
    private static long EndOf(TableDefinition table)
    {
        long end = (long)table.SwitchAddress + table.SwitchSize;
        foreach (StoredValues? values in new[] { table.Cells, table.XAxis?.Values, table.YAxis?.Values })
        {
            if (values is not null)
            {
                end = Math.Max(end, values.End);
            }
        }
        return end;
    }

    private static void CheckSize(int size)
    {
        if (size < 1 || size > 10_000)
        {
            throw new FormatException($"a size of {size} doesn't make sense.");
        }
    }

    /// <summary>
    /// A hex address as definitions write it: "56A98" or "0xc0c78".
    /// </summary>
    internal static int ParseHex(string? text)
    {
        string hex = (text ?? "").Trim();
        if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            hex = hex[2..];
        }

        if (!int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int value) || value < 0)
        {
            throw new FormatException($"\"{text}\" isn't a hex address.");
        }
        return value;
    }

    /// <summary>
    /// Hex bytes as a switch state writes them: "42 C8 00 00".
    /// </summary>
    private static byte[] ParseBytes(string? text)
    {
        string[] parts = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var bytes = new byte[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!byte.TryParse(parts[i], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[i]))
            {
                throw new FormatException($"\"{text}\" isn't a list of hex bytes.");
            }
        }
        return bytes;
    }
}
