using System.Globalization;
using System.Text;
using RomTrace.Trace;

namespace RomTrace.RomEditor;

/// <summary>
/// One part of a combined table, found in the ROM and lined up with the base table.
/// </summary>
/// <param name="Times">for <see cref="PartWay.AddTimes"/>, the name of the typed-in value it's multiplied by</param>
/// <param name="AcrossGoesBy">the base table's axis that the part's axis across the top goes by; null when the part is one cell wide, or that axis is typed in</param>
/// <param name="DownGoesBy">the same for the part's axis down the side</param>
/// <param name="AcrossTypedKey">the key of the typed value the part's axis across the top is read at, when it goes by none of the base's axes; null otherwise</param>
/// <param name="DownTypedKey">the same for the part's axis down the side</param>
public sealed record LinedUpPart(TableDefinition Table, PartWay Way, string? Times, Axis? AcrossGoesBy, Axis? DownGoesBy,
    string? AcrossTypedKey = null, string? DownTypedKey = null);

/// <summary>
/// A recipe whose base table this ROM has, but which can't be worked out on it, and why.
/// </summary>
/// <param name="Reason">one sentence, like "Fuel Temp Comp's Coolant axis is in F, but Fuel Base's is in C."</param>
public sealed record UnavailableCombinedTable(TableStack Recipe, TableDefinition Base, string Reason);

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
/// cell is worked out at that cell's axis values, between the part's cells around it. An axis
/// that goes by none of the base's is read at a value typed in above the grid instead (see
/// <see cref="TypedBox"/>), the same for every cell.
/// </remarks>
public sealed class CombinedTable(TableStack recipe, TableDefinition baseTable, IReadOnlyList<LinedUpPart> parts, IReadOnlyList<TypedBox> boxes)
{
    /// <summary>
    /// The recipe it's made from, as written.
    /// </summary>
    public TableStack Recipe { get; } = recipe;

    public string Name => Recipe.Name;

    public TableDefinition Base { get; } = baseTable;

    public IReadOnlyList<LinedUpPart> Parts { get; } = parts;

    /// <summary>
    /// The values typed in above its grid, in the order its parts are listed.
    /// </summary>
    public IReadOnlyList<TypedBox> Boxes { get; } = boxes;

    /// <summary>
    /// How it's worked out, as a sum, like "Base Timing + Advance × IAM", with ", worked out
    /// from left to right" when there's more than one part.
    /// </summary>
    public string Formula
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
                return $"+ {part.Table.Name} × {TypedBoxes.ValueName(part.Times!)}";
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
    public bool UsesIam => TypedBoxes.Find(Boxes, TypedValueKeys.Iam) is not null;

    /// <summary>
    /// The value a box is at: the one typed in, if any, or where the box starts. The IAM is a
    /// share of the advance.
    /// </summary>
    /// <param name="typedValues">the values typed in, by key; keys are compared ignoring capitals</param>
    public double ValueOf(IReadOnlyDictionary<string, double> typedValues, string key)
    {
        foreach (KeyValuePair<string, double> typed in typedValues)
        {
            if (TypedValueKeys.Same(typed.Key, key))
            {
                return typed.Value;
            }
        }
        TypedBox? box = TypedBoxes.Find(Boxes, key);
        // Every key a part uses has a box, so this is only a fallback: all of it.
        return box?.Start ?? 1;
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
    /// <param name="unavailable">
    /// the recipes whose base table the ROM has but which can't be worked out on it, each with
    /// why. Most ROMs haven't got the base table of every recipe, so those aren't in either list.
    /// </param>
    public static List<CombinedTable> FindAll(RomImage rom, IReadOnlyList<TableStack> stacks, out List<UnavailableCombinedTable> unavailable)
    {
        var found = new List<CombinedTable>();
        unavailable = [];
        foreach (TableStack stack in stacks)
        {
            TableDefinition? baseTable = FirstTableCalled(rom, stack.Base);
            if (baseTable is null)
            {
                continue;
            }

            CombinedTable? combined = Make(rom, stack, out string? reason);
            // One that can be worked out still can't be shown under the name of one of the ROM's
            // own tables: it's listed faded, so the ROM's own table is the one opened by that name.
            reason ??= WhyTheNameIsTaken(rom, stack.Name);
            if (combined is null || reason is not null)
            {
                unavailable.Add(new UnavailableCombinedTable(stack, baseTable, reason!));
                continue;
            }
            found.Add(combined);
        }
        return found;
    }

    /// <summary>
    /// The combined table one recipe makes on this ROM, or null when it can't be worked out on
    /// it, with why in <paramref name="reason"/> (only the first reason found). Its name isn't
    /// checked against the ROM's own tables' (see <see cref="WhyTheNameIsTaken"/>), so a recipe
    /// can still be shown in the builder while its name is being put right.
    /// </summary>
    /// <param name="who">
    /// who a reason about a missing table is about: "This ROM" for the open one, or "It" when the
    /// ROM is already named just before, as in "other.bin can't work this out. It hasn't got Fuel Base."
    /// </param>
    public static CombinedTable? Make(RomImage rom, TableStack stack, out string? reason, string who = ThisRom)
    {
        TableDefinition? baseTable = FirstTableCalled(rom, stack.Base);
        if (baseTable is null)
        {
            reason = HasntGot(stack.Base, who);
            return null;
        }

        var parts = new List<LinedUpPart>();
        reason = LineUpParts(rom, stack, baseTable, parts, who);
        if (reason is not null)
        {
            return null;
        }
        return new CombinedTable(stack, baseTable, parts, TypedBoxes.For(rom, parts));
    }

    /// <summary>
    /// "This ROM hasn't got ..." when the ROM has none of the recipe's base tables, or null
    /// when it has one.
    /// </summary>
    public static string? WhyTheBaseIsMissing(RomImage rom, TableStack stack)
    {
        if (FirstTableCalled(rom, stack.Base) is not null)
        {
            return null;
        }
        return HasntGot(stack.Base, ThisRom);
    }

    /// <summary>
    /// Finds each part's table and lines it up with the base table, adding it to
    /// <paramref name="parts"/>. Returns why the recipe can't be worked out on this ROM, or
    /// null when it can. Only the first reason found is given.
    /// </summary>
    private static string? LineUpParts(RomImage rom, TableStack stack, TableDefinition baseTable, List<LinedUpPart> parts, string who)
    {
        var partTables = new List<TableDefinition>();
        foreach (TablePart part in stack.Parts)
        {
            TableDefinition? table = FirstTableCalled(rom, part.Tables);
            if (table is null)
            {
                return HasntGot(part.Tables, who);
            }
            partTables.Add(table);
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

    // Who a reason about a missing table is about, unless the caller says otherwise.
    private const string ThisRom = "This ROM";

    private static string HasntGot(List<string> names, string who)
    {
        if (names.Count == 1)
        {
            return $"{who} hasn't got {names[0]}.";
        }
        return $"{who} hasn't got any of {string.Join(", ", names)}.";
    }

    /// <summary>
    /// "The ROM has a table of its own called ..." when one of the ROM's own tables has this
    /// name, or null. A combined table is named in the same list as the ROM's own tables, where
    /// two of the same name couldn't be told apart, and capitals don't tell them apart either.
    /// </summary>
    public static string? WhyTheNameIsTaken(RomImage rom, string name)
    {
        foreach (TableDefinition table in rom.Tables)
        {
            if (string.Equals(table.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return $"The ROM has a table of its own called {name}.";
            }
        }
        return null;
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
        string? acrossTypedKey = null;
        if (table.SizeX > 1)
        {
            across = BaseAxisFor(baseTable, table.XAxis);
            string? problem = WhyItCantGoBy(rom, baseTable, across, table, table.XAxis, table.SizeX);
            if (problem is not null)
            {
                return problem;
            }
            if (across is null)
            {
                acrossTypedKey = TypedValueKeys.ForAxis(table.XAxis!);
            }
        }

        Axis? down = null;
        string? downTypedKey = null;
        if (table.SizeY > 1)
        {
            down = BaseAxisFor(baseTable, table.YAxis);
            string? problem = WhyItCantGoBy(rom, baseTable, down, table, table.YAxis, table.SizeY);
            if (problem is not null)
            {
                return problem;
            }
            if (down is null)
            {
                downTypedKey = TypedValueKeys.ForAxis(table.YAxis!);
            }
        }

        if (across is not null && ReferenceEquals(across, down))
        {
            // Then the part would be read along a diagonal, which isn't what either axis means.
            return $"{table.Name}'s {table.XAxis!.Name} and {table.YAxis!.Name} axes both go by {baseTable.Name}'s {AxisWords(across)}.";
        }

        parts.Add(new LinedUpPart(table, part.Way, part.Times, across, down, acrossTypedKey, downTypedKey));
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
    /// the same thing, or be typed in when none does (<paramref name="baseAxis"/> is null). Null
    /// when it can.
    /// </summary>
    private static string? WhyItCantGoBy(RomImage rom, TableDefinition baseTable, Axis? baseAxis, TableDefinition table, Axis? axis, int size)
    {
        if (baseAxis is null)
        {
            return WhyItCantBeTypedIn(rom, table, axis, size);
        }

        // An axis is never typed in when the base has one following the same thing: if the
        // units differ, a typed value would hide that the two are the same.
        string? unitsProblem = WhyTheUnitsDontMatch(baseTable, baseAxis, table, axis!);
        if (unitsProblem is not null)
        {
            return unitsProblem;
        }

        int baseSize = ReferenceEquals(baseAxis, baseTable.XAxis) ? baseTable.SizeX : baseTable.SizeY;
        if (NumbersAlong(rom, baseAxis, baseSize, fromFile: false) is null)
        {
            return LabelsArentNumbers(baseTable, baseAxis);
        }
        if (NumbersAlong(rom, axis!, size, fromFile: false) is null)
        {
            return LabelsArentNumbers(table, axis!);
        }
        return null;
    }

    /// <summary>
    /// Why a part's axis that goes by none of the base's can't be read at a value typed in, or
    /// null when it can. The box needs a name to go by, and numbers along the axis to read
    /// between.
    /// </summary>
    private static string? WhyItCantBeTypedIn(RomImage rom, TableDefinition table, Axis? axis, int size)
    {
        if (axis is null || (!FollowsLoggedValue(axis) && string.IsNullOrWhiteSpace(axis.Name)))
        {
            return $"{table.Name}'s {AxisWords(axis)} doesn't say what it follows, so it can't be lined up or typed in.";
        }
        if (NumbersAlong(rom, axis, size, fromFile: false) is null)
        {
            return LabelsArentNumbers(table, axis);
        }
        return null;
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
    /// <param name="fromFile">true for the values in the file (as opened or last saved), false for them now</param>
    internal static List<double>? NumbersAlong(RomImage rom, Axis axis, int size, bool fromFile)
    {
        if (axis.Values is not null)
        {
            return ReadAll(rom, axis.Values, fromFile);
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
    /// An axis label without the leftovers of how it's stored: a float holds about 7
    /// significant digits, so 20.1 comes out as 20.100000381469727, and a sum in a scaling
    /// can leave 0.30000000000000004. Fixed labels are already as they read.
    /// </summary>
    /// <remarks>
    /// Rounded to what the storage can hold, never to the axis's display format: that can be
    /// coarser than the labels (0 and 0.4 shown as "0"), and would make two labels one.
    /// </remarks>
    internal static double LabelAsItReads(Axis axis, double label)
    {
        if (axis.Values is null || !double.IsFinite(label))
        {
            return label;
        }
        string significantDigits = axis.Values.Storage.IsFloat ? "G7" : "G15";
        string text = label.ToString(significantDigits, CultureInfo.InvariantCulture);
        return double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Every label of an axis as it reads (see <see cref="LabelAsItReads"/>), for finding
    /// where a typed value falls: typing a label as it reads must land exactly on it.
    /// </summary>
    internal static List<double> LabelsAsTheyRead(Axis axis, List<double> labels)
    {
        var read = new List<double>();
        foreach (double label in labels)
        {
            read.Add(LabelAsItReads(axis, label));
        }
        return read;
    }

    // Every value, from the file or as it is now.
    private static List<double> ReadAll(RomImage rom, StoredValues values, bool fromFile)
    {
        if (fromFile)
        {
            return rom.ReadAllOriginalValues(values);
        }
        return rom.ReadAllValues(values);
    }

    /// <summary>
    /// How each base cell is shown: base × Factor + Added, with every part put together with
    /// it in turn. Row by row, like the base table's cells.
    /// </summary>
    /// <param name="typedValues">the values typed in, by key (see <see cref="TypedValueKeys"/>); a box with none typed is at its start</param>
    /// <param name="fromFile">true to work it out from the parts as they are in the file (as opened or last saved), for the changed marks</param>
    public List<FactorAndAdded> ShownAs(RomImage rom, IReadOnlyDictionary<string, double> typedValues, bool fromFile = false)
    {
        int cellCount = Base.SizeX * Base.SizeY;
        var shownAs = new List<FactorAndAdded>();
        for (int index = 0; index < cellCount; index++)
        {
            shownAs.Add(FactorAndAdded.None);
        }

        foreach (LinedUpPart part in Parts)
        {
            List<double> values = ValuesAtBaseCells(rom, part, typedValues, fromFile);
            double times = TimesValue(part, typedValues);
            for (int index = 0; index < cellCount; index++)
            {
                shownAs[index] = WithPartPutTogether(shownAs[index], part.Way, values[index], times);
            }
        }
        return shownAs;
    }

    /// <summary>
    /// For an addTimes part, the typed value it's multiplied by; 1 for any other.
    /// </summary>
    internal double TimesValue(LinedUpPart part, IReadOnlyDictionary<string, double> typedValues)
    {
        if (part.Way != PartWay.AddTimes)
        {
            return 1;
        }
        return ValueOf(typedValues, TypedValueKeys.ForValue(part.Times!));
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
    /// <param name="fromFile">true to use the base's values in the file (as opened or last saved)</param>
    public List<double> Totals(RomImage rom, List<FactorAndAdded> shownAs, bool fromFile = false)
    {
        List<double> baseValues = ReadAll(rom, Base.Cells!, fromFile);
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
    internal List<double> ValuesAtBaseCells(RomImage rom, LinedUpPart part, IReadOnlyDictionary<string, double> typedValues, bool fromFile)
    {
        TableDefinition table = part.Table;
        List<double> values = ReadAll(rom, table.Cells!, fromFile);
        List<double> columns = PlacesAlong(rom, table.XAxis, table.SizeX, part.AcrossGoesBy, part.AcrossTypedKey, typedValues, fromFile);
        List<double> rows = PlacesAlong(rom, table.YAxis, table.SizeY, part.DownGoesBy, part.DownTypedKey, typedValues, fromFile);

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
    /// <param name="baseAxis">the base axis the part's axis goes by; null when it's typed in, or the part is one cell long that way</param>
    /// <param name="typedKey">the key of the typed value the part's axis is read at; null when it goes by a base axis, or is one cell long</param>
    private List<double> PlacesAlong(RomImage rom, Axis? partAxis, int partSize, Axis? baseAxis, string? typedKey,
        IReadOnlyDictionary<string, double> typedValues, bool fromFile)
    {
        int cellCount = Base.SizeX * Base.SizeY;
        var places = new List<double>();
        // One cell long, it's the same all along; typed in, it's at that value all along.
        if (baseAxis is null)
        {
            double place = 0;
            if (typedKey is not null)
            {
                // Lining up only types in axes that have numbers along them.
                List<double> labels = LabelsAsTheyRead(partAxis!, NumbersAlong(rom, partAxis!, partSize, fromFile)!);
                place = AxisPosition.Find(labels, ValueOf(typedValues, typedKey));
            }
            for (int index = 0; index < cellCount; index++)
            {
                places.Add(place);
            }
            return places;
        }

        bool baseAxisIsAcross = ReferenceEquals(baseAxis, Base.XAxis);
        // Lining up only keeps parts where both have numbers along them.
        List<double> baseLabels = NumbersAlong(rom, baseAxis, baseAxisIsAcross ? Base.SizeX : Base.SizeY, fromFile)!;
        List<double> partLabels = NumbersAlong(rom, partAxis!, partSize, fromFile)!;

        for (int index = 0; index < cellCount; index++)
        {
            // The cell's value along that base axis: its column's across the top, its row's down the side.
            double label = baseAxisIsAcross ? baseLabels[index % Base.SizeX] : baseLabels[index / Base.SizeX];
            places.Add(AxisPosition.Find(partLabels, label));
        }
        return places;
    }

    /// <summary>
    /// The parts' axes read at this typed value that it's past the end of, in words like "Fuel
    /// Temp Comp's Coolant axis (20 to 120)". There, the value at the axis's end is used.
    /// </summary>
    public List<string> AxesPastTheirEnds(RomImage rom, string key, double value)
    {
        var past = new List<string>();
        foreach (LinedUpPart part in Parts)
        {
            if (part.AcrossTypedKey is not null && TypedValueKeys.Same(part.AcrossTypedKey, key))
            {
                AddIfPastTheEnd(rom, part.Table, part.Table.XAxis!, part.Table.SizeX, value, past);
            }
            if (part.DownTypedKey is not null && TypedValueKeys.Same(part.DownTypedKey, key))
            {
                AddIfPastTheEnd(rom, part.Table, part.Table.YAxis!, part.Table.SizeY, value, past);
            }
        }
        return past;
    }

    private static void AddIfPastTheEnd(RomImage rom, TableDefinition table, Axis axis, int size, double value, List<string> past)
    {
        List<double> labels = NumbersAlong(rom, axis, size, fromFile: false)!;
        // Compared as the ends read, so typing an end as it's shown (20.1 for a float stored as
        // 20.100000381) isn't taken as past it.
        double lowest = LabelAsItReads(axis, labels.Min());
        double highest = LabelAsItReads(axis, labels.Max());
        if (value < lowest || value > highest)
        {
            past.Add($"{table.Name}'s {AxisWords(axis)} ({TypedValueText.Number(lowest)} to {TypedValueText.Number(highest)})");
        }
    }
}
