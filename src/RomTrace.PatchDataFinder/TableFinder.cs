using RomTrace.PatchMaker;
using RomTrace.PatchMaker.Sh;
using RomTrace.RomEditor;

namespace RomTrace.PatchDataFinder;

/// <param name="LeftOut">each table the definition has that can't go in, and why</param>
/// <param name="WithoutPartner">each table that's in, but not the one that goes with it. These aren't picked</param>
public sealed record FoundTables(
    IReadOnlyList<PatchableTable> Tables,
    IReadOnlyList<string> LeftOut,
    IReadOnlyList<TableWithoutPartner> WithoutPartner);

public sealed record TableWithoutPartner(string Name, string Partner);

/// <summary>
/// Finds the places the ECU's program gets each table's address from.
/// </summary>
public static class TableFinder
{
    private static readonly Sh2eProcessor Processor = new();

    // How far into a table's description the address of its cells is.
    private const int OneAxisCellsAt = 8;
    private const int TwoAxisCellsAt = 12;

    // The most a patch data file can have for one table. With that many, some of the places are most
    // likely other numbers that happen to look like the pointer.
    private const int MostPointers = 16;

    public static FoundTables Find(Rom rom, IReadOnlyList<TableDefinition> defined)
    {
        var found = new List<PatchableTable>();
        var leftOut = new List<string>();
        var sameValues = new HashSet<string>();
        foreach (KnownTable known in KnownTables.All)
        {
            List<TableDefinition> sameName = defined.Where(table => table.Name == known.Name).ToList();
            if (sameName.Count == 0)
            {
                continue;
            }
            if (sameName.Count > 1)
            {
                leftOut.Add($"{known.Name}: the definition has more than one table with this name.");
                continue;
            }

            StoredValues? cells = sameName[0].Cells;
            if (cells is null)
            {
                leftOut.Add($"{known.Name}: the definition doesn't say where its values are.");
                continue;
            }
            if (found.FirstOrDefault(other => Overlap(other, cells)) is { } sharing)
            {
                leftOut.Add($"{known.Name}: it shares its values with {sharing.Name}.");
                if (sharing.Cells == cells.Address && sharing.Length == cells.End - cells.Address)
                {
                    sameValues.Add(known.Name);
                }
                continue;
            }

            PatchableTable table = WithoutPointers(known, sameName[0], cells);
            List<TablePointer> pointers = table.Across * table.Down == 1 ? PointersToValue(rom, table) : PointersToDescriptions(rom, table);
            string? problem = WhyNotSafe(rom, table, pointers);
            if (problem is not null)
            {
                leftOut.Add($"{known.Name}: {problem}");
                continue;
            }
            found.Add(table with { Pointers = pointers });
        }

        // A table with the very same values as one that's found is tuned with it, so it isn't missing.
        HashSet<string> tuned = found.Select(table => table.Name).Concat(sameValues).ToHashSet();
        List<TableWithoutPartner> withoutPartner = FindWithoutPartner(found, tuned);
        return new FoundTables(found.Select(table => FitPartners(table, found, withoutPartner)).ToList(), leftOut, withoutPartner);
    }

    private static bool Overlap(PatchableTable other, StoredValues cells) =>
        cells.Address < other.Cells + other.Length && other.Cells < cells.End;

    private static PatchableTable WithoutPointers(KnownTable known, TableDefinition table, StoredValues cells) => new(
        known.Name,
        known.Group,
        known.Picked,
        known.GoesWith is null ? [] : [known.GoesWith],
        (uint)cells.Address,
        table.SizeX,
        table.SizeY,
        (byte)cells.Storage.Size,
        Pointers: []);

    // The program reads a single value straight from where it is.
    private static List<TablePointer> PointersToValue(Rom rom, PatchableTable table) =>
        rom.PlacesHolding(table.Cells).Select(at => new TablePointer((uint)at, table.Cells, TablePointerKind.Value)).ToList();

    // For the rest, the program has a description of the table, which holds the address of the
    // cells, and finds that through a pointer.
    private static List<TablePointer> PointersToDescriptions(Rom rom, PatchableTable table)
    {
        var pointers = new List<TablePointer>();
        foreach (int description in Descriptions(rom, table))
        {
            foreach (int at in rom.PlacesHolding((uint)description))
            {
                pointers.Add(new TablePointer((uint)at, (uint)description, KindOf(table)));
            }
        }
        return pointers;
    }

    private static List<int> Descriptions(Rom rom, PatchableTable table)
    {
        TablePointerKind kind = KindOf(table);
        int length = Processor.DescriptionLength(kind);
        var descriptions = new List<int>();
        foreach (int cellsAt in rom.PlacesHolding(table.Cells))
        {
            int start = cellsAt - CellsAt(kind);
            if (start < 0 || start + length > rom.Bytes.Length)
            {
                continue;
            }
            byte[] description = rom.Bytes.AsSpan(start, length).ToArray();
            if (Processor.WhyNotItsDescription(description, kind, table) is null)
            {
                descriptions.Add(start);
            }
        }
        return descriptions;
    }

    // If the program also gets to the table some way this doesn't know, that part would go on using
    // the ROM's values while the rest uses the ones in RAM.
    private static string? WhyNotSafe(Rom rom, PatchableTable table, List<TablePointer> pointers)
    {
        if (table.Across * table.Down > 1)
        {
            int places = rom.PlacesHolding(table.Cells).Count;
            int descriptions = Descriptions(rom, table).Count;
            if (descriptions == 0)
            {
                return "the program has no description of it with the definition's size.";
            }
            if (places > descriptions)
            {
                return "its address is also somewhere that isn't a description of it.";
            }
        }
        if (pointers.Count == 0)
        {
            return "nothing in the program points to it.";
        }
        return pointers.Count > MostPointers
            ? $"{pointers.Count} places look like pointers to it, more than the {MostPointers} a patch can change."
            : null;
    }

    // Goes both ways: the engine can switch between the two, so either one alone is half the job.
    private static List<TableWithoutPartner> FindWithoutPartner(List<PatchableTable> found, HashSet<string> tuned)
    {
        var without = new List<TableWithoutPartner>();
        foreach (KnownTable known in KnownTables.All.Where(known => known.GoesWith is not null))
        {
            string partner = known.GoesWith!;
            if (found.Any(table => table.Name == known.Name) && !tuned.Contains(partner))
            {
                without.Add(new TableWithoutPartner(known.Name, partner));
            }
            if (found.Any(table => table.Name == partner) && !tuned.Contains(known.Name))
            {
                without.Add(new TableWithoutPartner(partner, known.Name));
            }
        }
        return without;
    }

    // A draft can only name partners that are in it.
    private static PatchableTable FitPartners(PatchableTable table, List<PatchableTable> found, List<TableWithoutPartner> withoutPartner) => table with
    {
        GoesWith = table.GoesWith.Where(partner => found.Any(other => other.Name == partner)).ToList(),
        Picked = table.Picked && withoutPartner.All(without => without.Name != table.Name),
    };

    private static TablePointerKind KindOf(PatchableTable table) =>
        table.Across == 1 || table.Down == 1 ? TablePointerKind.OneAxis : TablePointerKind.TwoAxis;

    private static int CellsAt(TablePointerKind kind) =>
        kind == TablePointerKind.OneAxis ? OneAxisCellsAt : TwoAxisCellsAt;
}
