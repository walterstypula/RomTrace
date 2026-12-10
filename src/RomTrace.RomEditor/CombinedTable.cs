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
public sealed class CombinedTable(Recipe recipe, TableDefinition baseTable, IReadOnlyList<LinedUpPart> parts, IReadOnlyList<TypedBox> boxes)
{
    /// <summary>
    /// The recipe it's made from, as written.
    /// </summary>
    public Recipe Recipe { get; } = recipe;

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
            past.Add($"{table.Name}'s {CombinedTableFinder.AxisWords(axis)} ({TypedValueText.Number(lowest)} to {TypedValueText.Number(highest)})");
        }
    }
}
