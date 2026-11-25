using System.Globalization;
using System.Text;
using RomTrace.Trace;

namespace RomTrace.RomEditor;

/// <summary>
/// One part of a combined table, found in the ROM and lined up with the base table.
/// </summary>
/// <param name="Times">for <see cref="PartWay.AddTimes"/>, the name of the typed-in value it's multiplied by</param>
/// <param name="AcrossGoesBy">the base table's axis that the part's axis across the top goes by; null when the part is one cell wide</param>
/// <param name="DownGoesBy">the same for the part's axis down the side; null when the part is one cell tall</param>
public sealed record LinedUpPart(TableDefinition Table, PartWay Way, string? Times, Axis? AcrossGoesBy, Axis? DownGoesBy);

/// <summary>
/// A table that isn't stored in the ROM, but worked out from several that are: a base table,
/// with each part put together with it in turn. It's shown on the base table's axes, and
/// changing it changes the base table.
/// </summary>
/// <remarks>
/// The parts are applied in the order listed, left to right: a base of 12, then an advance of
/// 4 added, then +4%, then -1% is ((12 + 4) × 1.04) × 0.99 = 16.47. However many parts there
/// are, each cell's total is always base × Factor + Added (here 1.0296 and 4.12), which is
/// what lets typing a total be turned back into a base value.
///
/// A part can have different axes from the base table, and in another order. Each of its axes
/// is lined up with the base axis that measures the same thing: the one that follows the same
/// logged value, or, when either follows none, has the same name. Then its value at each base
/// cell is worked out at that cell's axis values, between the part's cells around it.
/// </remarks>
public sealed class CombinedTable(string name, TableDefinition baseTable, IReadOnlyList<LinedUpPart> parts)
{
    /// <summary>
    /// The key of the IAM among the typed-in values. It holds the IAM as a share of the
    /// advance, from 0 to 1, whatever kind of ECU it is.
    /// </summary>
    public static readonly string IamKey = ValueKey(TableStacks.Iam);

    public string Name { get; } = name;

    public TableDefinition Base { get; } = baseTable;

    public IReadOnlyList<LinedUpPart> Parts { get; } = parts;

    /// <summary>
    /// How it's worked out, in words, like "Base Timing + Advance × IAM. Changing a value
    /// changes Base Timing."
    /// </summary>
    public string Description
    {
        get
        {
            var text = new StringBuilder(Base.Name);
            foreach (LinedUpPart part in Parts)
            {
                text.Append(' ').Append(PartInWords(part));
            }
            if (Parts.Count > 1)
            {
                text.Append(", worked out from left to right");
            }
            text.Append($". Changing a value changes {Base.Name}.");
            return text.ToString();
        }
    }

    private static string PartInWords(LinedUpPart part)
    {
        switch (part.Way)
        {
            case PartWay.Add:
                return $"+ {part.Table.Name}";
            case PartWay.AddTimes:
                return $"+ {part.Table.Name} × {part.Times}";
            case PartWay.Percent:
                // It multiplies everything before it, so it mustn't read like adding.
                return $"× (1 + {part.Table.Name} %)";
            case PartWay.Multiply:
                return $"× {part.Table.Name}";
            default:
                throw new InvalidOperationException($"There's no way of putting a part together called {part.Way}.");
        }
    }

    /// <summary>
    /// Whether any part is added times the IAM, so the IAM changes what's shown.
    /// </summary>
    public bool UsesIam
    {
        get
        {
            foreach (LinedUpPart part in Parts)
            {
                if (part.Way == PartWay.AddTimes && IsIam(part.Times))
                {
                    return true;
                }
            }
            return false;
        }
    }

    private static bool IsIam(string? timesName) => string.Equals(timesName, TableStacks.Iam, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The key of a typed-in value that an addTimes part is multiplied by, like "value:IAM".
    /// Names are compared ignoring capitals, so "iam" is the same value.
    /// </summary>
    public static string ValueKey(string timesName) => "value:" + timesName;

    /// <summary>
    /// A typed-in value, found by its key ignoring capitals. One that hasn't been typed is 1:
    /// for the IAM, that's all of the advance.
    /// </summary>
    public static double TypedValue(IReadOnlyDictionary<string, double> typedValues, string key)
    {
        foreach (KeyValuePair<string, double> typed in typedValues)
        {
            if (string.Equals(typed.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return typed.Value;
            }
        }
        return 1;
    }

    /// <summary>
    /// True if the base table, or any part's table, has unsaved changes.
    /// </summary>
    public bool IsModified(RomImage rom)
    {
        if (rom.IsModified(Base))
        {
            return true;
        }
        foreach (LinedUpPart part in Parts)
        {
            if (rom.IsModified(part.Table))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The combined tables this ROM has: one for each recipe whose tables it has (the first
    /// name of each that it has), when they can be lined up.
    /// </summary>
    /// <remarks>
    /// For now, only recipes that can be shown without typing anything in but the IAM are kept:
    /// every part's axes go by the base table's, and the only value a part is multiplied by is
    /// the IAM.
    /// </remarks>
    /// <param name="leftOut">
    /// why each recipe whose base table the ROM has was left out anyway, for the log: a user
    /// whose own recipe doesn't show has something to go on. (Most ROMs haven't got the base
    /// table of every recipe, so those aren't listed.)
    /// </param>
    public static List<CombinedTable> FindAll(RomImage rom, IReadOnlyList<TableStack> stacks, out List<string> leftOut)
    {
        var found = new List<CombinedTable>();
        leftOut = [];
        foreach (TableStack stack in stacks)
        {
            TableDefinition? baseTable = FirstTableCalled(rom, stack.Base);
            if (baseTable is null)
            {
                continue;
            }

            var parts = new List<LinedUpPart>();
            string? reason = LineUpParts(rom, stack, baseTable, parts);
            if (reason is not null)
            {
                leftOut.Add($"{stack.Name}: {reason}");
                continue;
            }
            found.Add(new CombinedTable(stack.Name, baseTable, parts));
        }
        return found;
    }

    /// <summary>
    /// Finds each part's table and lines it up with the base table, adding it to
    /// <paramref name="parts"/>. Returns why the recipe can't be worked out on this ROM, or
    /// null when it can. Only the first reason found is given.
    /// </summary>
    private static string? LineUpParts(RomImage rom, TableStack stack, TableDefinition baseTable, List<LinedUpPart> parts)
    {
        var partTables = new List<TableDefinition>();
        foreach (TablePart part in stack.Parts)
        {
            TableDefinition? table = FirstTableCalled(rom, part.Tables);
            if (table is null)
            {
                return HasntGot(part.Tables);
            }
            partTables.Add(table);
        }

        if (HasOwnTableCalled(rom, stack.Name))
        {
            // Otherwise the list would have two tables of the same name.
            return $"The ROM has a table of its own called {stack.Name}.";
        }

        string? problem = SwitchAmong(baseTable, partTables) ?? PickedTwice(baseTable, partTables) ?? SharedPlace(baseTable, partTables);
        if (problem is not null)
        {
            return problem;
        }

        for (int i = 0; i < partTables.Count; i++)
        {
            problem = LineUp(rom, baseTable, partTables[i], stack.Parts[i], parts);
            if (problem is not null)
            {
                return problem;
            }
        }
        return null;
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

    private static string HasntGot(List<string> names)
    {
        if (names.Count == 1)
        {
            return $"This ROM hasn't got {names[0]}.";
        }
        return $"This ROM hasn't got any of {string.Join(", ", names)}.";
    }

    // A combined table is named in the same list as the ROM's own tables, where capitals don't
    // tell two names apart, so neither can they here.
    private static bool HasOwnTableCalled(RomImage rom, string name)
    {
        foreach (TableDefinition table in rom.Tables)
        {
            if (string.Equals(table.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static string? SwitchAmong(TableDefinition baseTable, List<TableDefinition> partTables)
    {
        foreach (TableDefinition table in AllTables(baseTable, partTables))
        {
            if (table.Cells is null)
            {
                return $"{table.Name} is a switch, so it has no values to work with.";
            }
        }
        return null;
    }

    // A base picked as a part too would change under itself when a total is typed, so it
    // could never be set to what was asked for. A part picked twice is most likely a slip.
    private static string? PickedTwice(TableDefinition baseTable, List<TableDefinition> partTables)
    {
        var seen = new List<TableDefinition>();
        foreach (TableDefinition table in AllTables(baseTable, partTables))
        {
            if (seen.Contains(table))
            {
                return $"{table.Name} is picked twice.";
            }
            seen.Add(table);
        }
        return null;
    }

    private static List<TableDefinition> AllTables(TableDefinition baseTable, List<TableDefinition> partTables) => [baseTable, .. partTables];

    /// <summary>
    /// Why the tables can't be combined because two of them are stored in the same bytes, or
    /// null when none are. Tables of different names can be: definitions sometimes describe one
    /// place in the ROM twice.
    /// </summary>
    /// <remarks>
    /// Typing a total writes the base's cells, so a part read from any of those bytes would
    /// change under it, and the total could never be what was asked for. A part's cells in the
    /// base's axis values would change when the axis does. Two parts in the same bytes would
    /// count those values twice. Axes in the same bytes are fine: many ROMs keep one axis for
    /// several tables.
    /// </remarks>
    private static string? SharedPlace(TableDefinition baseTable, List<TableDefinition> partTables)
    {
        List<StoredValues> baseAxes = StoredAxes(baseTable);
        foreach (TableDefinition part in partTables)
        {
            bool shared = Overlaps(baseTable.Cells!, part.Cells!)
                || OverlapsAny(baseTable.Cells!, StoredAxes(part))
                || OverlapsAny(part.Cells!, baseAxes);
            if (shared)
            {
                return SharePlace(part, baseTable);
            }
        }

        for (int i = 0; i < partTables.Count; i++)
        {
            for (int j = i + 1; j < partTables.Count; j++)
            {
                if (Overlaps(partTables[i].Cells!, partTables[j].Cells!))
                {
                    return SharePlace(partTables[j], partTables[i]);
                }
            }
        }
        return null;
    }

    private static string SharePlace(TableDefinition a, TableDefinition b) =>
        $"{a.Name} and {b.Name} share their place in the ROM, so they can't be combined.";

    // The axes of a table that are stored in the ROM (fixed labels aren't).
    private static List<StoredValues> StoredAxes(TableDefinition table)
    {
        var axes = new List<StoredValues>();
        foreach (Axis? axis in new[] { table.XAxis, table.YAxis })
        {
            if (axis?.Values is not null)
            {
                axes.Add(axis.Values);
            }
        }
        return axes;
    }

    private static bool OverlapsAny(StoredValues values, List<StoredValues> others)
    {
        foreach (StoredValues other in others)
        {
            if (Overlaps(values, other))
            {
                return true;
            }
        }
        return false;
    }

    // Whether two runs of numbers have any byte in common.
    private static bool Overlaps(StoredValues a, StoredValues b) => a.Address < b.End && b.Address < a.End;

    /// <summary>
    /// Lines up one part's axes with the base table's, and adds it to <paramref name="parts"/>.
    /// Returns why it can't be, or null when it can.
    /// </summary>
    private static string? LineUp(RomImage rom, TableDefinition baseTable, TableDefinition table, TablePart part, List<LinedUpPart> parts)
    {
        // One cell long, an axis is the same all along, so there's nothing to line up.
        Axis? across = null;
        if (table.SizeX > 1)
        {
            across = BaseAxisFor(baseTable, table.XAxis);
            string? problem = WhyItCantGoBy(rom, baseTable, across, table, table.XAxis, table.SizeX);
            if (problem is not null)
            {
                return problem;
            }
        }

        Axis? down = null;
        if (table.SizeY > 1)
        {
            down = BaseAxisFor(baseTable, table.YAxis);
            string? problem = WhyItCantGoBy(rom, baseTable, down, table, table.YAxis, table.SizeY);
            if (problem is not null)
            {
                return problem;
            }
        }

        if (across is not null && ReferenceEquals(across, down))
        {
            // Then the part would be read along a diagonal, which isn't what either axis means.
            return $"{table.Name}'s {table.XAxis!.Name} and {table.YAxis!.Name} axes both go by {baseTable.Name}'s {AxisWords(across)}.";
        }

        if (part.Way == PartWay.AddTimes && !IsIam(part.Times))
        {
            return $"{table.Name} is added times {part.Times}, and only the IAM can be typed in for now.";
        }

        parts.Add(new LinedUpPart(table, part.Way, part.Times, across, down));
        return null;
    }

    /// <summary>
    /// The base table's axis that measures what a part's axis does, or null if none does.
    /// </summary>
    private static Axis? BaseAxisFor(TableDefinition baseTable, Axis? partAxis)
    {
        if (partAxis is null)
        {
            return null;
        }
        foreach (Axis? baseAxis in new[] { baseTable.XAxis, baseTable.YAxis })
        {
            if (baseAxis is not null && SameMeasure(baseAxis, partAxis))
            {
                return baseAxis;
            }
        }
        return null;
    }

    // The logged value an axis follows says best what it measures. Not every axis says, so
    // then the names have to do.
    private static bool SameMeasure(Axis baseAxis, Axis partAxis)
    {
        if (FollowsLoggedValue(baseAxis) && FollowsLoggedValue(partAxis))
        {
            return SameLoggedValue(baseAxis, partAxis);
        }
        if (string.IsNullOrWhiteSpace(baseAxis.Name) || string.IsNullOrWhiteSpace(partAxis.Name))
        {
            return false;
        }
        return string.Equals(baseAxis.Name.Trim(), partAxis.Name.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool FollowsLoggedValue(Axis axis) => !string.IsNullOrWhiteSpace(axis.LogParam);

    private static bool SameLoggedValue(Axis a, Axis b) =>
        FollowsLoggedValue(a) && FollowsLoggedValue(b) && string.Equals(a.LogParam!.Trim(), b.LogParam!.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Why a part's axis can't go by <paramref name="baseAxis"/>, the base axis that follows
    /// the same thing (null when none does), or null when it can.
    /// </summary>
    private static string? WhyItCantGoBy(RomImage rom, TableDefinition baseTable, Axis? baseAxis, TableDefinition table, Axis? axis, int size)
    {
        if (baseAxis is null)
        {
            return WhyItCantBeShownHere(rom, table, axis, size, baseTable);
        }

        // An axis is never typed in when the base has one following the same thing: if the
        // units differ, a typed value would hide that the two are the same.
        string? unitsProblem = WhyTheUnitsDontMatch(baseTable, baseAxis, table, axis!);
        if (unitsProblem is not null)
        {
            return unitsProblem;
        }

        int baseSize = ReferenceEquals(baseAxis, baseTable.XAxis) ? baseTable.SizeX : baseTable.SizeY;
        if (NumbersAlong(rom, baseAxis, baseSize) is null)
        {
            return LabelsArentNumbers(baseTable, baseAxis);
        }
        if (NumbersAlong(rom, axis!, size) is null)
        {
            return LabelsArentNumbers(table, axis!);
        }
        return null;
    }

    /// <summary>
    /// Why a part's axis that goes by none of the base's can't be shown: it would need a value
    /// typed in for it, which can't be done yet, or it couldn't even be typed in.
    /// </summary>
    private static string WhyItCantBeShownHere(RomImage rom, TableDefinition table, Axis? axis, int size, TableDefinition baseTable)
    {
        if (axis is null || (!FollowsLoggedValue(axis) && string.IsNullOrWhiteSpace(axis.Name)))
        {
            return $"{table.Name}'s {AxisWords(axis)} doesn't say what it follows, so it can't be lined up or typed in.";
        }
        if (NumbersAlong(rom, axis, size) is null)
        {
            return LabelsArentNumbers(table, axis);
        }
        return $"{table.Name}'s {AxisWords(axis)} goes by none of {baseTable.Name}'s axes, so it needs a value typed in, which can't be done yet.";
    }

    private static string LabelsArentNumbers(TableDefinition table, Axis axis) =>
        $"{table.Name}'s {AxisWords(axis)} has labels that aren't numbers, so it can't be lined up or typed in.";

    /// <summary>
    /// Why two axes that follow the same thing can't be lined up because of their units, or
    /// null when their units match.
    /// </summary>
    private static string? WhyTheUnitsDontMatch(TableDefinition baseTable, Axis baseAxis, TableDefinition table, Axis axis)
    {
        string baseUnits = baseAxis.Units.Trim();
        string units = axis.Units.Trim();
        bool baseHasUnits = baseUnits.Length > 0;
        bool hasUnits = units.Length > 0;

        if (!baseHasUnits && !hasUnits)
        {
            return null;
        }
        if (!baseHasUnits || !hasUnits)
        {
            // Following the same logged value, they're the same thing in the same units, even
            // if one doesn't say so. Matched only by name, there's nothing to go on.
            if (SameLoggedValue(baseAxis, axis))
            {
                return null;
            }
            if (!hasUnits)
            {
                return $"{table.Name}'s {AxisWords(axis)} gives no units, so it can't be checked against {baseTable.Name}'s.";
            }
            return $"{baseTable.Name}'s {AxisWords(baseAxis)} gives no units, so it can't be checked against {table.Name}'s.";
        }
        if (!SameUnits(baseUnits, units))
        {
            return $"{table.Name}'s {AxisWords(axis)} is in {units}, but {baseTable.Name}'s is in {baseUnits}.";
        }
        return null;
    }

    /// <summary>
    /// Whether two axes' units are the same, however each definition writes them: "Degrees F"
    /// and "F" match either way round. Both must give units.
    /// </summary>
    internal static bool SameUnits(string a, string b) => UnitsMatch.Matches(a, b) || UnitsMatch.Matches(b, a);

    // "Engine Speed axis", or just "axis" for one with no name.
    private static string AxisWords(Axis? axis)
    {
        if (axis is null || string.IsNullOrWhiteSpace(axis.Name))
        {
            return "axis";
        }
        return $"{axis.Name} axis";
    }

    /// <summary>
    /// The numbers along an axis: its values stored in the ROM, or its fixed labels if they're
    /// all numbers, one for each cell. Null otherwise.
    /// </summary>
    private static List<double>? NumbersAlong(RomImage rom, Axis axis, int size)
    {
        if (axis.Values is not null)
        {
            return rom.ReadAllValues(axis.Values);
        }
        if (axis.Labels is null || axis.Labels.Count < size)
        {
            return null;
        }

        var numbers = new List<double>();
        for (int i = 0; i < size; i++)
        {
            if (!double.TryParse(axis.Labels[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
            {
                return null;
            }
            numbers.Add(number);
        }
        return numbers;
    }

    /// <summary>
    /// How each base cell is shown: base × Factor + Added, with every part put together with
    /// it in turn. Row by row, like the base table's cells.
    /// </summary>
    /// <param name="typedValues">the values typed in, by key (see <see cref="ValueKey"/>); one not there is 1</param>
    public List<FactorAndAdded> ShownAs(RomImage rom, IReadOnlyDictionary<string, double> typedValues)
    {
        int cellCount = Base.SizeX * Base.SizeY;
        var shownAs = new List<FactorAndAdded>();
        for (int index = 0; index < cellCount; index++)
        {
            shownAs.Add(FactorAndAdded.None);
        }

        foreach (LinedUpPart part in Parts)
        {
            List<double> values = ValuesAtBaseCells(rom, part);
            double times = part.Way == PartWay.AddTimes ? TypedValue(typedValues, ValueKey(part.Times!)) : 1;
            for (int index = 0; index < cellCount; index++)
            {
                shownAs[index] = WithPartPutTogether(shownAs[index], part.Way, values[index], times);
            }
        }
        return shownAs;
    }

    /// <summary>
    /// What a cell is shown as, once one more part's value is put together with what came before.
    /// </summary>
    private static FactorAndAdded WithPartPutTogether(FactorAndAdded before, PartWay way, double value, double times)
    {
        switch (way)
        {
            case PartWay.Add:
                return before with { Added = before.Added + value };
            case PartWay.AddTimes:
                return before with { Added = before.Added + value * times };
            case PartWay.Percent:
                // Everything so far is multiplied, the base and what's been added to it.
                double factor = 1 + value / 100;
                return new FactorAndAdded(before.Factor * factor, before.Added * factor);
            case PartWay.Multiply:
                return new FactorAndAdded(before.Factor * value, before.Added * value);
            default:
                throw new InvalidOperationException($"There's no way of putting a part together called {way}.");
        }
    }

    /// <summary>
    /// The combined values: each base cell as it's shown (from <see cref="ShownAs"/>).
    /// </summary>
    public List<double> Totals(RomImage rom, List<FactorAndAdded> shownAs)
    {
        List<double> baseValues = rom.ReadAllValues(Base.Cells!);
        var totals = new List<double>();
        for (int index = 0; index < baseValues.Count; index++)
        {
            totals.Add(shownAs[index].Show(baseValues[index]));
        }
        return totals;
    }

    /// <summary>
    /// A part's value at each base cell, between the part's cells around it. Row by row, like
    /// the base table's cells.
    /// </summary>
    private List<double> ValuesAtBaseCells(RomImage rom, LinedUpPart part)
    {
        TableDefinition table = part.Table;
        List<double> values = rom.ReadAllValues(table.Cells!);
        List<double> columns = PlacesAlong(rom, table.XAxis, table.SizeX, part.AcrossGoesBy);
        List<double> rows = PlacesAlong(rom, table.YAxis, table.SizeY, part.DownGoesBy);

        var atBaseCells = new List<double>();
        for (int index = 0; index < Base.SizeX * Base.SizeY; index++)
        {
            atBaseCells.Add(TableInterpolation.ValueAt(values, table.SizeX, table.SizeY, columns[index], rows[index]));
        }
        return atBaseCells;
    }

    /// <summary>
    /// Where each base cell falls along one of a part's axes, counted in the part's cells (1.5
    /// is halfway between its second and third). Row by row, like the base table's cells.
    /// </summary>
    /// <param name="baseAxis">the base axis the part's axis goes by; null when the part is one cell long that way</param>
    private List<double> PlacesAlong(RomImage rom, Axis? partAxis, int partSize, Axis? baseAxis)
    {
        int cellCount = Base.SizeX * Base.SizeY;
        var places = new List<double>();
        // One cell long, it's the same all along.
        if (baseAxis is null)
        {
            for (int index = 0; index < cellCount; index++)
            {
                places.Add(0);
            }
            return places;
        }

        bool baseAxisIsAcross = ReferenceEquals(baseAxis, Base.XAxis);
        // Lining up only keeps parts where both have numbers along them.
        List<double> baseLabels = NumbersAlong(rom, baseAxis, baseAxisIsAcross ? Base.SizeX : Base.SizeY)!;
        List<double> partLabels = NumbersAlong(rom, partAxis!, partSize)!;

        for (int index = 0; index < cellCount; index++)
        {
            // The cell's value along that base axis: its column's across the top, its row's down the side.
            double label = baseAxisIsAcross ? baseLabels[index % Base.SizeX] : baseLabels[index / Base.SizeX];
            places.Add(AxisPosition.Find(partLabels, label));
        }
        return places;
    }
}
