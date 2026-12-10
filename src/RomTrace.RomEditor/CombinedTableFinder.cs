using RomTrace.Trace;

namespace RomTrace.RomEditor;

/// <summary>
/// A recipe whose base table this ROM has, but which can't be worked out on it, and why.
/// </summary>
/// <param name="Reason">one sentence, like "Fuel Temp Comp's Coolant axis is in F, but Fuel Base's is in C."</param>
public sealed record UnavailableCombinedTable(Recipe Recipe, TableDefinition Base, string Reason);

/// <summary>
/// Finds the combined tables a ROM has, and says why a recipe can't be worked out on it when
/// it can't: a table missing, a switch, a table picked twice, tables sharing bytes, or axes
/// that won't line up.
/// </summary>
/// <remarks>
/// Kept apart from the combined table itself: whether a recipe can be made on a ROM is a
/// question asked before there is any table to work values out from.
/// </remarks>
public static class CombinedTableFinder
{
    /// <summary>
    /// The combined tables this ROM has: one for each recipe whose tables it has (the first
    /// name of each that it has), when they can be lined up.
    /// </summary>
    /// <param name="unavailable">
    /// the recipes whose base table the ROM has but which can't be worked out on it, each with
    /// why. Most ROMs haven't got the base table of every recipe, so those aren't in either list.
    /// </param>
    public static List<CombinedTable> FindAll(RomImage rom, IReadOnlyList<Recipe> recipes, out List<UnavailableCombinedTable> unavailable)
    {
        var found = new List<CombinedTable>();
        unavailable = [];
        foreach (Recipe recipe in recipes)
        {
            TableDefinition? baseTable = FirstTableCalled(rom, recipe.Base);
            if (baseTable is null)
            {
                continue;
            }

            CombinedTable? combined = Make(rom, recipe, out string? reason);
            // One that can be worked out still can't be shown under the name of one of the ROM's
            // own tables: it's listed faded, so the ROM's own table is the one opened by that name.
            reason ??= WhyTheNameIsTaken(rom, recipe.Name);
            if (combined is null || reason is not null)
            {
                unavailable.Add(new UnavailableCombinedTable(recipe, baseTable, reason!));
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
    public static CombinedTable? Make(RomImage rom, Recipe recipe, out string? reason, string who = ThisRom)
    {
        TableDefinition? baseTable = FirstTableCalled(rom, recipe.Base);
        if (baseTable is null)
        {
            reason = HasntGot(recipe.Base, who);
            return null;
        }

        var parts = new List<LinedUpPart>();
        reason = LineUpParts(rom, recipe, baseTable, parts, who);
        if (reason is not null)
        {
            return null;
        }
        return new CombinedTable(recipe, baseTable, parts, TypedBoxes.For(rom, parts));
    }

    /// <summary>
    /// "This ROM hasn't got ..." when the ROM has none of the recipe's base tables, or null
    /// when it has one.
    /// </summary>
    public static string? WhyTheBaseIsMissing(RomImage rom, Recipe recipe)
    {
        if (FirstTableCalled(rom, recipe.Base) is not null)
        {
            return null;
        }
        return HasntGot(recipe.Base, ThisRom);
    }

    /// <summary>
    /// Finds each part's table and lines it up with the base table, adding it to
    /// <paramref name="parts"/>. Returns why the recipe can't be worked out on this ROM, or
    /// null when it can. Only the first reason found is given.
    /// </summary>
    private static string? LineUpParts(RomImage rom, Recipe recipe, TableDefinition baseTable, List<LinedUpPart> parts, string who)
    {
        var partTables = new List<TableDefinition>();
        foreach (RecipePart part in recipe.Parts)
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
            problem = LineUp(rom, baseTable, partTables[i], recipe.Parts[i], parts);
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
    private static string? LineUp(RomImage rom, TableDefinition baseTable, TableDefinition table, RecipePart part, List<LinedUpPart> parts)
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
        if (CombinedTable.NumbersAlong(rom, baseAxis, baseSize, fromFile: false) is null)
        {
            return LabelsArentNumbers(baseTable, baseAxis);
        }
        if (CombinedTable.NumbersAlong(rom, axis!, size, fromFile: false) is null)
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
        if (CombinedTable.NumbersAlong(rom, axis, size, fromFile: false) is null)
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
    internal static string AxisWords(Axis? axis)
    {
        if (axis is null || string.IsNullOrWhiteSpace(axis.Name))
        {
            return "axis";
        }
        return $"{axis.Name} axis";
    }
}
