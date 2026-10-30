using SsmLogger.Trace;

namespace SsmLogger.RomEditor;

/// <summary>
/// A table that isn't stored in the ROM, but worked out from two that are: base + advance × IAM.
/// It's shown on the base table's axes, and changing it changes the base table.
/// </summary>
/// <remarks>
/// The advance table can have different axes from the base table, and in another order. Each
/// of its axes is lined up with the base axis that measures the same thing: the one that
/// follows the same logged value, or failing that, has the same name. Then its value at each
/// base cell is worked out at that cell's axis values, between the advance cells around it.
///
/// Changing a value to 30 when the advance there adds 4 sets the base to 26. The advance table
/// stays as it is.
/// </remarks>
public sealed class CombinedTable(string name, TableDefinition baseTable, TableDefinition advance)
{
    public string Name { get; } = name;

    public TableDefinition Base { get; } = baseTable;

    public TableDefinition Advance { get; } = advance;

    public string Description => $"{Base.Name} + {Advance.Name} × IAM. Changing a value changes {Base.Name}.";

    /// <summary>
    /// The combined tables this ROM has: one for each recipe whose tables it has (the first
    /// name of each that it has), when they can be lined up.
    /// </summary>
    /// <remarks>
    /// A recipe named like one of the ROM's own tables is left out, so the list never has two
    /// tables of the same name.
    /// </remarks>
    /// <param name="leftOut">
    /// why each recipe whose tables the ROM has was left out anyway, for the log: a user whose
    /// own recipe doesn't show has something to go on. (Most ROMs haven't got the tables of
    /// every recipe, so those aren't listed.)
    /// </param>
    public static List<CombinedTable> FindAll(RomImage rom, IReadOnlyList<TableStack> stacks, out List<string> leftOut)
    {
        var found = new List<CombinedTable>();
        leftOut = [];
        foreach (TableStack stack in stacks)
        {
            TableDefinition? baseTable = FirstTableCalled(rom, stack.Base);
            TableDefinition? advance = FirstTableCalled(rom, stack.Advance);
            if (baseTable is null || advance is null)
            {
                continue;
            }

            if (rom.FindTable(stack.Name) is not null)
            {
                leftOut.Add($"{stack.Name}: the ROM has a table of its own called that.");
            }
            else if (baseTable.Cells is null || advance.Cells is null)
            {
                leftOut.Add($"{stack.Name}: a switch has no values to add up.");
            }
            else if (baseTable == advance)
            {
                // Changing the total would change the advance under it too, so it could
                // never be set to what was asked for.
                leftOut.Add($"{stack.Name}: its base and advance are the same table.");
            }
            else if (!CanLineUp(baseTable, advance))
            {
                leftOut.Add($"{stack.Name}: {advance.Name}'s axes can't be matched with {baseTable.Name}'s. Each needs values stored in the ROM, not fixed labels, and the same logged value or name as one of them.");
            }
            else
            {
                found.Add(new CombinedTable(stack.Name, baseTable, advance));
            }
        }
        return found;
    }

    private static TableDefinition? FirstTableCalled(RomImage rom, List<string> names)
    {
        foreach (string name in names)
        {
            TableDefinition? table = rom.FindTable(name);
            if (table is not null)
            {
                return table;
            }
        }
        return null;
    }

    /// <summary>
    /// Whether the advance can be worked out at every base cell: each of its axes that's more
    /// than one cell long goes by a different one of the base table's axes.
    /// </summary>
    private static bool CanLineUp(TableDefinition baseTable, TableDefinition advance)
    {
        var usedBaseAxes = new List<Axis>();
        return AxisLinesUp(baseTable, advance.XAxis, advance.SizeX, usedBaseAxes)
            && AxisLinesUp(baseTable, advance.YAxis, advance.SizeY, usedBaseAxes);
    }

    // Whether one advance axis goes by a base axis that no other advance axis goes by. The base
    // axis it goes by is added to usedBaseAxes.
    private static bool AxisLinesUp(TableDefinition baseTable, Axis? advanceAxis, int size, List<Axis> usedBaseAxes)
    {
        // One cell long, it's the same all along, so there's nothing to line up.
        if (size == 1)
        {
            return true;
        }
        Axis? baseAxis = BaseAxisFor(baseTable, advanceAxis);
        if (baseAxis is null || usedBaseAxes.Contains(baseAxis))
        {
            return false;
        }
        usedBaseAxes.Add(baseAxis);
        return true;
    }

    /// <summary>
    /// The base table's axis that measures what an advance axis does, or null if neither does.
    /// Both need values stored in the ROM: fixed labels can't be lined up.
    /// </summary>
    private static Axis? BaseAxisFor(TableDefinition baseTable, Axis? advanceAxis)
    {
        if (advanceAxis?.Values is null)
        {
            return null;
        }
        foreach (Axis? baseAxis in new[] { baseTable.XAxis, baseTable.YAxis })
        {
            if (baseAxis?.Values is not null && SameMeasure(baseAxis, advanceAxis))
            {
                return baseAxis;
            }
        }
        return null;
    }

    // The logged value an axis follows says best what it measures. Not every axis says, so
    // then the names have to do.
    private static bool SameMeasure(Axis baseAxis, Axis advanceAxis)
    {
        if (baseAxis.LogParam is not null && advanceAxis.LogParam is not null)
        {
            return string.Equals(baseAxis.LogParam, advanceAxis.LogParam, StringComparison.OrdinalIgnoreCase);
        }
        return string.Equals(baseAxis.Name, advanceAxis.Name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// What's added to each base cell: the advance there, times the IAM. Row by row, like the
    /// base table's cells.
    /// </summary>
    public List<double> AddedValues(RomImage rom, double iam)
    {
        List<double> advanceValues = rom.ReadAllValues(Advance.Cells!);
        List<double> columns = PlacesAlong(rom, Advance.XAxis, Advance.SizeX);
        List<double> rows = PlacesAlong(rom, Advance.YAxis, Advance.SizeY);

        var added = new List<double>();
        for (int index = 0; index < Base.SizeX * Base.SizeY; index++)
        {
            added.Add(TableInterpolation.ValueAt(advanceValues, Advance.SizeX, Advance.SizeY, columns[index], rows[index]) * iam);
        }
        return added;
    }

    /// <summary>
    /// The combined values: each base cell plus what's added to it.
    /// </summary>
    public List<double> Totals(RomImage rom, double iam)
    {
        List<double> baseValues = rom.ReadAllValues(Base.Cells!);
        List<double> added = AddedValues(rom, iam);
        var totals = new List<double>();
        for (int index = 0; index < baseValues.Count; index++)
        {
            totals.Add(baseValues[index] + added[index]);
        }
        return totals;
    }

    /// <summary>
    /// Where each base cell falls along one of the advance table's axes, counted in the advance
    /// table's cells (1.5 is halfway between its second and third). Row by row, like the base
    /// table's cells.
    /// </summary>
    private List<double> PlacesAlong(RomImage rom, Axis? advanceAxis, int advanceSize)
    {
        int cellCount = Base.SizeX * Base.SizeY;
        // One cell long, it's the same all along.
        if (advanceSize == 1)
        {
            return Enumerable.Repeat(0.0, cellCount).ToList();
        }

        // FindAll only keeps recipes where this is found.
        Axis baseAxis = BaseAxisFor(Base, advanceAxis)!;
        List<double> baseLabels = rom.ReadAllValues(baseAxis.Values!);
        List<double> advanceLabels = rom.ReadAllValues(advanceAxis!.Values!);
        bool baseAxisIsAcross = baseAxis == Base.XAxis;

        var places = new List<double>();
        for (int index = 0; index < cellCount; index++)
        {
            // The cell's value along that base axis: its column's across the top, its row's down the side.
            double label = baseAxisIsAcross ? baseLabels[index % Base.SizeX] : baseLabels[index / Base.SizeX];
            places.Add(AxisPosition.Find(advanceLabels, label));
        }
        return places;
    }
}
