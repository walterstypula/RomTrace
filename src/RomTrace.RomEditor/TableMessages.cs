namespace RomTrace.RomEditor;

/// <summary>
/// Builds the <see cref="RomTableMessage"/> for the table being shown: its values as text,
/// numbers and colours, and which of them have changed.
/// </summary>
internal static class TableMessages
{
    /// <param name="romNumber">which ROM the table is in, as the page knows it</param>
    /// <param name="compare">the ROM being compared with, or null</param>
    public static RomTableMessage ForTable(RomImage rom, TableDefinition table, int romNumber, ComparedRom? compare)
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
            States: table.States.Select(state => state.Name).ToList(),
            State: table.Kind == TableKind.Switch ? rom.SwitchState(table) : null,
            FineIncrement: scaling.FineIncrement,
            CoarseIncrement: scaling.CoarseIncrement,
            Compare: compare?.Describe(rom, table));
    }

    /// <summary>
    /// A combined table: its base table, with the other parts put together with each cell. Its
    /// axes are the base table's, and are changed there, not here. It isn't compared with
    /// another ROM.
    /// </summary>
    /// <param name="typedValues">the values typed in, by key; the IAM is a share of the advance: 1 is all of it, 0 none</param>
    public static RomTableMessage ForCombinedTable(RomImage rom, CombinedTable combined, int romNumber, IReadOnlyDictionary<string, double> typedValues)
    {
        RomTableMessage baseMessage = ForTable(rom, combined.Base, romNumber, compare: null);
        StoredValues baseCells = combined.Base.Cells!;
        Scaling scaling = baseCells.Scaling;
        List<FactorAndAdded> shownAs = combined.ShownAs(rom, typedValues);
        // The page shows the IAM the way this ROM's ECU counts it.
        double iamTop = EcuKinds.IamTop(rom.EcuKind);
        double iamShare = CombinedTable.TypedValue(typedValues, CombinedTable.IamKey);
        List<double> totals = combined.Totals(rom, shownAs);

        var cells = new List<string>();
        foreach (double total in totals)
        {
            cells.Add(scaling.Show(total));
        }

        // A changed cell shows what it was: the base table's value in the file, with the other
        // parts as they are now. (A change to another part's table isn't marked here.)
        var changed = new List<ChangedValue>();
        foreach (ChangedValue value in baseMessage.Changed)
        {
            if (value.Part == "cells")
            {
                double original = shownAs[value.Index].Show(rom.ReadOriginalValue(baseCells, value.Index));
                changed.Add(value with { Original = scaling.Show(original) });
            }
            else
            {
                changed.Add(value);
            }
        }

        // Everything not set here stays as the base table's: its kind, size, units, whether it
        // can be changed, its axes' labels, and how far each step goes.
        return baseMessage with
        {
            Name = combined.Name,
            Category = "Combined",
            Description = combined.Description,
            X = baseMessage.X is null ? null : baseMessage.X with { Editable = false },
            Y = baseMessage.Y is null ? null : baseMessage.Y with { Editable = false },
            Cells = cells,
            CellValues = GraphValues(totals),
            CellColours = ValueColours.ColoursFor(totals),
            Changed = changed,
            Combined = true,
            // Only a table the IAM changes has an IAM to show.
            Iam = combined.UsesIam ? iamShare * iamTop : null,
            IamTop = combined.UsesIam ? iamTop : null,
        };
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
