namespace RomTrace.RomEditor;

/// <summary>
/// A second ROM, opened to compare the open one with and to copy tables from. It's only read,
/// never changed.
/// </summary>
/// <remarks>
/// Tables are matched by name. Everything is shown the way the open ROM shows its own values,
/// and two values count as the same when they'd be shown the same. So a ROM whose definition
/// stores a table another way still compares by what the user sees.
/// </remarks>
public sealed class ComparedRom
{
    // Its tables by name. The status of every table is worked out after every command, so
    // looking each one up has to be quick.
    private readonly Dictionary<string, TableDefinition> _tablesByName = [];

    // Its combined tables, by name, and why it can't work out the rest. Combined tables are
    // matched ignoring capitals, as the open ROM finds its own. Only changed and read while a
    // command runs, one at a time.
    private Dictionary<string, CombinedTable> _combinedByName = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _whyNotCombined = new(StringComparer.OrdinalIgnoreCase);

    public ComparedRom(RomImage rom, string path, string xmlId, string car)
    {
        Rom = rom;
        Path = path;
        XmlId = xmlId;
        Car = car;
        foreach (TableDefinition table in rom.Tables)
        {
            // If two tables have the same name, the first one counts, as when the open ROM looks one up.
            _tablesByName.TryAdd(table.Name, table);
        }
    }

    public RomImage Rom { get; }

    /// <summary>
    /// The file's full path.
    /// </summary>
    public string Path { get; }

    public string XmlId { get; }

    /// <summary>
    /// e.g. "2005 USDM Subaru Forester XT MT"
    /// </summary>
    public string Car { get; }

    /// <summary>
    /// The table with this name, or null if this ROM hasn't got one.
    /// </summary>
    public TableDefinition? FindTable(string name) => _tablesByName.GetValueOrDefault(name);

    /// <summary>
    /// Works out its combined tables from the recipes, in place of any worked out before. Every
    /// recipe is tried, even one whose base it hasn't got, so there's a reason for each one it
    /// can't work out. A recipe named like one of its own tables still counts: only the open
    /// ROM's list has to tell the two apart.
    /// </summary>
    public void WorkOutCombinedTables(IReadOnlyList<TableStack> recipes)
    {
        // Filled in new lists and only then swapped in, so if working one out fails part way,
        // the ones from before are all still there, not half of them.
        var combinedByName = new Dictionary<string, CombinedTable>(StringComparer.OrdinalIgnoreCase);
        var whyNotCombined = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (TableStack recipe in recipes)
        {
            // "It", as the reason is shown after the file's name.
            CombinedTable? combined = CombinedTable.Make(Rom, recipe, out string? reason, who: "It");
            if (combined is null)
            {
                whyNotCombined.TryAdd(recipe.Name, reason!);
            }
            else
            {
                combinedByName.TryAdd(recipe.Name, combined);
            }
        }
        _combinedByName = combinedByName;
        _whyNotCombined = whyNotCombined;
    }

    /// <summary>
    /// Its combined table of this name, or null if it can't work one out.
    /// </summary>
    public CombinedTable? FindCombined(string name) => _combinedByName.GetValueOrDefault(name);

    /// <summary>
    /// Every combined table it can work out.
    /// </summary>
    public IEnumerable<CombinedTable> CombinedTables => _combinedByName.Values;

    /// <summary>
    /// Why it can't work out the combined table of this name, like "other.bin can't work this
    /// out. It hasn't got Fuel Base."
    /// </summary>
    public string WhyItCantWorkOut(string name)
    {
        string text = $"{Rom.FileName} can't work this out.";
        if (_whyNotCombined.TryGetValue(name, out string? reason))
        {
            text += " " + reason;
        }
        return text;
    }

    /// <summary>
    /// Whether two tables have the same kind, columns and rows, so each value has a match.
    /// </summary>
    public static bool SameShape(TableDefinition mine, TableDefinition theirs) =>
        mine.Kind == theirs.Kind && mine.SizeX == theirs.SizeX && mine.SizeY == theirs.SizeY;

    /// <summary>
    /// How the open ROM's table compares with this ROM's: "same", "differs", or "missing" if
    /// this ROM hasn't got it. Null for the checksums: they differ whenever anything else does,
    /// so marking them would say nothing.
    /// </summary>
    public string? StatusOf(RomImage open, TableDefinition mine)
    {
        if (mine.IsChecksum)
        {
            return null;
        }

        TableDefinition? theirs = FindTable(mine.Name);
        if (theirs is null)
        {
            return "missing";
        }
        return IsSame(open, mine, theirs) ? "same" : "differs";
    }

    /// <summary>
    /// This ROM's table of the same name, ready to show beside the open one, or null if this
    /// ROM hasn't got it.
    /// </summary>
    public CompareTableInfo? Describe(RomImage open, TableDefinition mine)
    {
        TableDefinition? theirs = FindTable(mine.Name);
        if (theirs is null)
        {
            return null;
        }

        bool sameShape = SameShape(mine, theirs);
        var different = new List<DifferentValue>();
        if (sameShape)
        {
            AddDifferences(open, mine.Cells, theirs.Cells, "cells", different);
            AddDifferences(open, mine.XAxis?.Values, theirs.XAxis?.Values, "x", different);
            AddDifferences(open, mine.YAxis?.Values, theirs.YAxis?.Values, "y", different);
        }

        var cells = new List<string>();
        List<double> numbers = [];
        if (theirs.Cells is not null)
        {
            numbers = Rom.ReadAllValues(theirs.Cells);
            Scaling scaling = mine.Cells?.Scaling ?? theirs.Cells.Scaling;
            foreach (double value in numbers)
            {
                cells.Add(scaling.Show(value));
            }
        }

        return new CompareTableInfo(
            File: Rom.FileName,
            SizeX: theirs.SizeX,
            SizeY: theirs.SizeY,
            XLabels: LabelsOf(theirs.XAxis, mine.XAxis, theirs.SizeX),
            YLabels: LabelsOf(theirs.YAxis, mine.YAxis, theirs.SizeY),
            Cells: cells,
            CellValues: TableMessages.GraphValues(numbers),
            CellColours: ValueColours.ColoursFor(numbers),
            XColours: ColoursOf(theirs.XAxis),
            YColours: ColoursOf(theirs.YAxis),
            State: theirs.Kind == TableKind.Switch ? Rom.SwitchState(theirs) : null,
            SameShape: sameShape,
            SameAxes: SameAxis(open, mine.XAxis, theirs.XAxis) && SameAxis(open, mine.YAxis, theirs.YAxis),
            Different: different);
    }

    /// <summary>
    /// How the open ROM's combined table compares with this ROM's of the same name: "same",
    /// "differs", or "missing" if this ROM can't work it out. The same means the same shape,
    /// base axes that read the same, and every total shown the same.
    /// </summary>
    /// <param name="typedValues">the values typed in, by key, as the open ROM's are worked out with</param>
    public string StatusOfCombined(RomImage open, CombinedTable mine, IReadOnlyDictionary<string, double> typedValues)
    {
        CombinedTable? theirs = FindCombined(mine.Name);
        if (theirs is null)
        {
            return "missing";
        }

        if (!SameShape(mine.Base, theirs.Base)
            || !SameAxis(open, mine.Base.XAxis, theirs.Base.XAxis)
            || !SameAxis(open, mine.Base.YAxis, theirs.Base.YAxis))
        {
            return "differs";
        }
        List<double> myTotals = mine.Totals(open, mine.ShownAs(open, typedValues));
        List<double> theirTotals = TotalsOf(mine, theirs, typedValues);
        return DifferentTotals(mine, myTotals, theirTotals).Count == 0 ? "same" : "differs";
    }

    /// <summary>
    /// This ROM's combined table of the same name, ready to show beside the open one: its
    /// totals on its base table's axes, everything shown as the open combined table shows its
    /// own. Null if this ROM can't work it out.
    /// </summary>
    /// <param name="myTotals">the open combined table's totals, row by row</param>
    /// <param name="typedValues">the values typed in, by key, as the open ROM's are worked out with</param>
    public CompareTableInfo? DescribeCombined(RomImage open, CombinedTable mine, List<double> myTotals, IReadOnlyDictionary<string, double> typedValues)
    {
        CombinedTable? theirs = FindCombined(mine.Name);
        if (theirs is null)
        {
            return null;
        }

        TableDefinition myBase = mine.Base;
        TableDefinition theirBase = theirs.Base;
        List<double> theirTotals = TotalsOf(mine, theirs, typedValues);

        bool sameShape = SameShape(myBase, theirBase);
        var different = new List<DifferentValue>();
        if (sameShape)
        {
            different.AddRange(DifferentTotals(mine, myTotals, theirTotals));
            AddDifferences(open, myBase.XAxis?.Values, theirBase.XAxis?.Values, "x", different);
            AddDifferences(open, myBase.YAxis?.Values, theirBase.YAxis?.Values, "y", different);
        }

        Scaling scaling = myBase.Cells!.Scaling;
        var cells = new List<string>();
        foreach (double total in theirTotals)
        {
            cells.Add(scaling.Show(total));
        }

        return new CompareTableInfo(
            File: Rom.FileName,
            SizeX: theirBase.SizeX,
            SizeY: theirBase.SizeY,
            XLabels: LabelsOf(theirBase.XAxis, myBase.XAxis, theirBase.SizeX),
            YLabels: LabelsOf(theirBase.YAxis, myBase.YAxis, theirBase.SizeY),
            Cells: cells,
            CellValues: TableMessages.GraphValues(theirTotals),
            CellColours: ValueColours.ColoursFor(theirTotals),
            XColours: ColoursOf(theirBase.XAxis),
            YColours: ColoursOf(theirBase.YAxis),
            State: null,
            SameShape: sameShape,
            SameAxes: SameAxis(open, myBase.XAxis, theirBase.XAxis) && SameAxis(open, myBase.YAxis, theirBase.YAxis),
            Different: different,
            CombinedFrom: CombinedFrom(mine, theirs));
    }

    /// <summary>
    /// This ROM's combined table's totals, worked out at the values the open ROM's is shown at,
    /// so the two are compared like for like. Row by row, like its base table's cells.
    /// </summary>
    /// <remarks>
    /// A box not typed in yet is at the open ROM's start, not this ROM's: each ROM's tables can
    /// start a box at a different value. A box only this ROM's table needs is at its own start,
    /// until it's typed in.
    /// </remarks>
    internal List<double> TotalsOf(CombinedTable mine, CombinedTable theirs, IReadOnlyDictionary<string, double> typedValues)
    {
        var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, double> typed in typedValues)
        {
            values[typed.Key] = typed.Value;
        }
        foreach (TypedBox box in mine.Boxes)
        {
            values[box.Key] = mine.ValueOf(typedValues, box.Key);
        }
        return theirs.Totals(Rom, theirs.ShownAs(Rom, values));
    }

    // Each total of the open combined table that isn't shown the same as this ROM's, with this
    // ROM's. Both must have as many.
    private static List<DifferentValue> DifferentTotals(CombinedTable mine, List<double> myTotals, List<double> theirTotals)
    {
        Scaling scaling = mine.Base.Cells!.Scaling;
        var different = new List<DifferentValue>();
        for (int i = 0; i < myTotals.Count; i++)
        {
            string theirText = scaling.Show(theirTotals[i]);
            if (scaling.Show(myTotals[i]) != theirText)
            {
                different.Add(new DifferentValue("cells", i, theirText));
            }
        }
        return different;
    }

    /// <summary>
    /// The tables this ROM's combined table is made from, like "Base Timing B and Advance B",
    /// when any of them isn't the open ROM's table of the same name; null when they all are.
    /// A recipe can list several names for each table, and another ROM can have another of them.
    /// </summary>
    private static string? CombinedFrom(CombinedTable mine, CombinedTable theirs)
    {
        var used = new List<string> { theirs.Base.Name };
        bool anyOther = theirs.Base.Name != mine.Base.Name || theirs.Parts.Count != mine.Parts.Count;
        for (int i = 0; i < theirs.Parts.Count; i++)
        {
            string name = theirs.Parts[i].Table.Name;
            used.Add(name);
            if (i < mine.Parts.Count && name != mine.Parts[i].Table.Name)
            {
                anyOther = true;
            }
        }
        return anyOther ? TypedValueText.List(used) : null;
    }

    /// <summary>
    /// Whether an axis of the open table reads the same as this ROM's: both missing, the same
    /// fixed labels, or the same values.
    /// </summary>
    public bool SameAxis(RomImage open, Axis? mine, Axis? theirs)
    {
        if (mine is null || theirs is null)
        {
            return mine is null && theirs is null;
        }

        // An axis with fixed labels has no values to read, only its labels.
        if (mine.Values is null || theirs.Values is null)
        {
            return mine.Values is null && theirs.Values is null && mine.Labels!.SequenceEqual(theirs.Labels!);
        }
        return SameValues(open, mine.Values, theirs.Values);
    }

    private bool IsSame(RomImage open, TableDefinition mine, TableDefinition theirs)
    {
        if (!SameShape(mine, theirs))
        {
            return false;
        }

        if (mine.Kind == TableKind.Switch)
        {
            byte[] myBytes = open.ReadBytes(mine.SwitchAddress, mine.SwitchSize);
            byte[] theirBytes = Rom.ReadBytes(theirs.SwitchAddress, theirs.SwitchSize);
            return myBytes.AsSpan().SequenceEqual(theirBytes);
        }

        return SameAxis(open, mine.XAxis, theirs.XAxis)
            && SameAxis(open, mine.YAxis, theirs.YAxis)
            && SameValues(open, mine.Cells, theirs.Cells);
    }

    // Whether every value reads the same in both.
    private bool SameValues(RomImage open, StoredValues? mine, StoredValues? theirs)
    {
        if (mine is null || theirs is null)
        {
            return mine is null && theirs is null;
        }
        if (mine.Count != theirs.Count)
        {
            return false;
        }

        // Most of the time both ROMs store a table the same way, and most tables are the same:
        // then the bytes are the same, which is much quicker to check than reading every value.
        if (StoredAlike(mine, theirs))
        {
            byte[] myBytes = open.ReadBytes(mine.Address, mine.End - mine.Address);
            byte[] theirBytes = Rom.ReadBytes(theirs.Address, theirs.End - theirs.Address);
            if (myBytes.AsSpan().SequenceEqual(theirBytes))
            {
                return true;
            }
        }

        for (int i = 0; i < mine.Count; i++)
        {
            if (!SameValue(open, mine, theirs, i))
            {
                return false;
            }
        }
        return true;
    }

    // Adds each value that differs. Nothing for a part that only one of them has, or that's a
    // different length: those can't be matched value by value.
    private void AddDifferences(RomImage open, StoredValues? mine, StoredValues? theirs, string part, List<DifferentValue> different)
    {
        if (mine is null || theirs is null || mine.Count != theirs.Count)
        {
            return;
        }

        for (int i = 0; i < mine.Count; i++)
        {
            if (!SameValue(open, mine, theirs, i))
            {
                different.Add(new DifferentValue(part, i, mine.Scaling.Show(Rom.ReadValue(theirs, i))));
            }
        }
    }

    // Both values shown the way the open ROM shows its own.
    private bool SameValue(RomImage open, StoredValues mine, StoredValues theirs, int index)
    {
        string myText = mine.Scaling.Show(open.ReadValue(mine, index));
        string theirText = mine.Scaling.Show(Rom.ReadValue(theirs, index));
        return myText == theirText;
    }

    // Stored as the same kind of number, turned into a value by the same formula.
    private static bool StoredAlike(StoredValues mine, StoredValues theirs) =>
        mine.Storage.Size == theirs.Storage.Size
        && mine.Storage.IsFloat == theirs.Storage.IsFloat
        && mine.Storage.IsSigned == theirs.Storage.IsSigned
        && mine.Storage.BigEndian == theirs.Storage.BigEndian
        && mine.Scaling.Expression == theirs.Scaling.Expression;

    // A colour for each of an axis's labels, or null with no axis. Fixed labels have no values,
    // so no colours.
    private List<string>? ColoursOf(Axis? axis)
    {
        if (axis is null)
        {
            return null;
        }
        if (axis.Values is null)
        {
            return [];
        }
        return ValueColours.ColoursFor(Rom.ReadAllValues(axis.Values));
    }

    /// <summary>
    /// The labels to show along an axis of this ROM's table, or null if there's no axis there.
    /// Shown as the open table shows its own axis, if it has one with values.
    /// </summary>
    /// <param name="size">how many columns (or rows) the table has: one label for each</param>
    private List<string>? LabelsOf(Axis? theirs, Axis? mine, int size)
    {
        if (theirs is null)
        {
            return null;
        }

        var labels = new List<string>();
        if (theirs.Values is null)
        {
            labels.AddRange(theirs.Labels!);
        }
        else
        {
            Scaling scaling = mine?.Values?.Scaling ?? theirs.Values.Scaling;
            foreach (double value in Rom.ReadAllValues(theirs.Values))
            {
                labels.Add(scaling.Show(value));
            }
        }

        // A fixed axis can have fewer labels than the table has rows. Leave the rest blank.
        while (labels.Count < size)
        {
            labels.Add("");
        }
        return labels;
    }
}
