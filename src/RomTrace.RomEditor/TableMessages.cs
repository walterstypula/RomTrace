namespace RomTrace.RomEditor;

/// <summary>
/// Builds the <see cref="RomTableMessage"/> for the table being shown: its values as text,
/// numbers and colours, and which of them have changed.
/// </summary>
internal static class TableMessages
{
    /// <param name="romNumber">which ROM the table is in, as the page knows it</param>
    /// <param name="compare">the ROM being compared with, or null</param>
    /// <param name="followNotes">what to say about following the car along its axes, or null for nothing</param>
    public static RomTableMessage ForTable(RomImage rom, TableDefinition table, int romNumber, ComparedRom? compare, FollowNotes? followNotes = null)
    {
        var changed = new List<ChangedValue>();
        List<string> cells = ShowAll(rom, table.Cells, "cells", changed);
        List<double> numbers = ReadAll(rom, table.Cells);
        Scaling scaling = table.Cells?.Scaling ?? Scaling.Raw;
        bool editable = !table.IsChecksum && (table.Kind == TableKind.Switch || scaling.CanConvertBack);

        return new RomTableMessage(
            RomNumber: romNumber,
            Name: table.Name,
            Kind: KindName(table.Kind),
            Category: table.Category,
            Description: table.Description,
            Units: scaling.Units,
            Editable: editable,
            SizeX: table.SizeX,
            SizeY: table.SizeY,
            X: AxisInfo(rom, table.XAxis, table.SizeX, "x", changed),
            Y: AxisInfo(rom, table.YAxis, table.SizeY, "y", changed),
            Cells: cells,
            CellValues: GraphValues(numbers),
            CellColours: ValueColours.ColoursFor(numbers),
            Changed: changed,
            ChangedBy: NamedChanges(rom, table),
            States: table.States.Select(state => state.Name).ToList(),
            State: table.Kind == TableKind.Switch ? rom.SwitchState(table) : null,
            FineIncrement: scaling.FineIncrement,
            CoarseIncrement: scaling.CoarseIncrement,
            Compare: compare?.Describe(rom, table),
            XFollowNote: followNotes?.X,
            YFollowNote: followNotes?.Y);
    }

    /// <summary>
    /// A combined table: its base table, with the other parts put together with each cell. Its
    /// axes are the base table's, and are changed there, not here. While comparing, it's
    /// compared with the other ROM's combined table of the same name, worked out at the same
    /// typed values.
    /// </summary>
    /// <param name="typedValues">the values typed in, by key; the IAM is a share of the advance: 1 is all of it, 0 none</param>
    /// <param name="combinedNumber">goes up whenever a recipe or a typed value changes</param>
    /// <param name="compare">the ROM being compared with, or null</param>
    /// <param name="followNotes">what to say about following the car along the base table's axes, or null for nothing</param>
    public static RomTableMessage ForCombinedTable(RomImage rom, CombinedTable combined, int romNumber, IReadOnlyDictionary<string, double> typedValues,
        int combinedNumber, ComparedRom? compare = null, FollowNotes? followNotes = null)
    {
        RomTableMessage baseMessage = ForTable(rom, combined.Base, romNumber, compare: null, followNotes);
        Scaling scaling = combined.Base.Cells!.Scaling;
        List<double> totals = combined.Totals(rom, combined.ShownAs(rom, typedValues));

        var cells = new List<string>();
        foreach (double total in totals)
        {
            cells.Add(scaling.Show(total));
        }

        // The cells are marked by their totals; the base's axes as the base table marks them.
        List<ChangedValue> changed = ChangedTotals(rom, combined, typedValues, cells);
        foreach (ChangedValue value in baseMessage.Changed)
        {
            if (value.Part != "cells")
            {
                changed.Add(value);
            }
        }

        List<TypedValueInfo> typed = CombinedTableText.TypedValues(combined, typedValues, rom.EcuKind);

        // The other ROM's combined table, or why it can't be worked out there. Its own boxes
        // come after this table's, so they can be typed into too; the "Shown at" line and the
        // description stay about this table.
        CompareTableInfo? compareInfo = null;
        string? compareProblem = null;
        var boxes = new List<TypedValueInfo>(typed);
        if (compare is not null)
        {
            CombinedTable? theirs = compare.FindCombined(combined.Name);
            if (theirs is null)
            {
                compareProblem = compare.WhyItCantWorkOut(combined.Name);
            }
            else
            {
                compareInfo = compare.DescribeCombined(rom, combined, totals, typedValues);
                boxes.AddRange(CombinedTableText.TheirOwnBoxes(combined, theirs, typedValues, rom.EcuKind));
            }
        }

        // Everything not set here stays as the base table's: its kind, size, units, whether it
        // can be changed, its axes' labels, what's said about following the car along them, and
        // how far each step goes.
        return baseMessage with
        {
            Name = combined.Name,
            Category = "Combined",
            Description = CombinedTableText.Description(combined, typed, rom.EcuKind),
            X = baseMessage.X is null ? null : baseMessage.X with { Editable = false },
            Y = baseMessage.Y is null ? null : baseMessage.Y with { Editable = false },
            Cells = cells,
            CellValues = GraphValues(totals),
            CellColours = ValueColours.ColoursFor(totals),
            Changed = changed,
            Combined = true,
            TypedValues = boxes,
            ShownAt = CombinedTableText.ShownAt(rom, combined, typed),
            Breakdown = CombinedTableText.Breakdown(rom, combined, typedValues, totals),
            Recipe = CombinedTableText.Recipe(combined.Recipe),
            RecipeKind = Recipes.KindName(combined.Recipe.Kind),
            CombinedNumber = combinedNumber,
            Compare = compareInfo,
            CompareProblem = compareProblem,
        };
    }

    /// <summary>
    /// The cells whose total now differs, as shown, from their total in the file (as opened or
    /// last saved), each with what it was there.
    /// </summary>
    /// <remarks>
    /// Both totals are worked out in full, from the base, every part and every axis, so a change
    /// to a part's table, or to an axis that moves where a part is read, marks the cells it
    /// changes. Shown with the same typed values, so typing one marks nothing.
    /// </remarks>
    /// <param name="cells">the totals now, as shown</param>
    private static List<ChangedValue> ChangedTotals(RomImage rom, CombinedTable combined, IReadOnlyDictionary<string, double> typedValues, List<string> cells)
    {
        Scaling scaling = combined.Base.Cells!.Scaling;
        List<double> inFile = combined.Totals(rom, combined.ShownAs(rom, typedValues, fromFile: true), fromFile: true);

        var changed = new List<ChangedValue>();
        for (int index = 0; index < inFile.Count; index++)
        {
            string was = scaling.Show(inFile[index]);
            if (was != cells[index])
            {
                changed.Add(new ChangedValue("cells", index, was));
            }
        }
        return changed;
    }

    /// <summary>
    /// The table's cells and axis values that something other than the user changed last, with its name.
    /// </summary>
    private static List<NamedChange> NamedChanges(RomImage rom, TableDefinition table)
    {
        var found = new List<NamedChange>();
        AddNamedChanges(rom, table.Cells, "cells", found);
        AddNamedChanges(rom, table.XAxis?.Values, "x", found);
        AddNamedChanges(rom, table.YAxis?.Values, "y", found);
        return found;
    }

    private static void AddNamedChanges(RomImage rom, StoredValues? values, string part, List<NamedChange> found)
    {
        if (values is null)
        {
            return;
        }
        for (int i = 0; i < values.Count; i++)
        {
            string? name = rom.ChangedBy(values, i);
            if (name is not null)
            {
                found.Add(new NamedChange(part, i, name));
            }
        }
    }

    // "3D", "2D" or "Switch", as the page shows it.
    public static string KindName(TableKind kind) => kind switch
    {
        TableKind.Table3D => "3D",
        TableKind.Table2D => "2D",
        _ => "Switch",
    };

    // The values for the graphs. One that isn't a number (a formula dividing by zero, say)
    // can't be sent as JSON, so it goes as null.
    public static List<double?> GraphValues(List<double> numbers)
    {
        var values = new List<double?>();
        foreach (double number in numbers)
        {
            values.Add(double.IsFinite(number) ? number : null);
        }
        return values;
    }

    private static RomAxisInfo? AxisInfo(RomImage rom, Axis? axis, int size, string part, List<ChangedValue> changed)
    {
        if (axis is null)
        {
            return null;
        }

        List<string> labels = axis.Values is not null
            ? ShowAll(rom, axis.Values, part, changed)
            : axis.Labels!.ToList();

        // A static axis can have fewer labels than the table has rows. Leave the rest blank.
        while (labels.Count < size)
        {
            labels.Add("");
        }

        bool editable = axis.Values is not null && axis.Values.Scaling.CanConvertBack;
        // No colours for an axis with fixed labels: it has no values to read.
        List<string> colours = ValueColours.ColoursFor(ReadAll(rom, axis.Values));
        return new RomAxisInfo(axis.Name, axis.Units, labels, colours, editable, axis.LogParam);
    }

    // Every value, as a number (none for a part with no values, like a switch's cells).
    private static List<double> ReadAll(RomImage rom, StoredValues? values)
    {
        if (values is null)
        {
            return [];
        }
        return rom.ReadAllValues(values);
    }

    // Every value as text, and each one that's changed added to changed.
    private static List<string> ShowAll(RomImage rom, StoredValues? values, string part, List<ChangedValue> changed)
    {
        var shown = new List<string>();
        if (values is null)
        {
            return shown;
        }

        for (int i = 0; i < values.Count; i++)
        {
            shown.Add(values.Scaling.Show(rom.ReadValue(values, i)));
            if (rom.IsChanged(values, i))
            {
                changed.Add(new ChangedValue(part, i, values.Scaling.Show(rom.ReadOriginalValue(values, i))));
            }
        }
        return shown;
    }
}
