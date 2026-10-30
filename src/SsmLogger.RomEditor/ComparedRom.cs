namespace SsmLogger.RomEditor;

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
