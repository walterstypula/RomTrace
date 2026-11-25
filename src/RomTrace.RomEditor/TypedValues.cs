using System.Globalization;
using RomTrace.Trace;

namespace RomTrace.RomEditor;

/// <summary>
/// A value typed in above a combined table's grid, that a part is worked out at: a value an
/// addTimes part is multiplied by (like the IAM), or a part's axis that goes by none of the
/// base table's (like coolant temperature).
/// </summary>
/// <param name="Key">what it's kept by (see <see cref="TypedValueKeys"/>); parts with the same key share one box</param>
/// <param name="Name">the value's name, like "IAM", or the axis's, like "Coolant Temp"</param>
/// <param name="Units">the axis's units, or "" for a value</param>
/// <param name="Start">what it's worked out at until the user types one. For the IAM, a share of the advance.</param>
public sealed record TypedBox(string Key, string Name, string Units, double Start);

/// <summary>
/// The keys typed values are kept by. RomTrace makes them; the page only sends them back.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>"value:&lt;name&gt;" for a value an addTimes part is multiplied by, like "value:IAM".</item>
/// <item>"axis:log:&lt;logged value&gt;:&lt;units&gt;" for an axis that follows a logged value, like "axis:log:P99:C".</item>
/// <item>"axis:name:&lt;axis name&gt;:&lt;units&gt;" for one that follows none, by its name.</item>
/// </list>
/// Keys are compared ignoring capitals.
/// </remarks>
public static class TypedValueKeys
{
    /// <summary>
    /// The IAM's key. It holds the IAM as a share of the advance, from 0 to 1, whatever kind
    /// of ECU it is.
    /// </summary>
    public static readonly string Iam = "value:" + TableStacks.Iam;

    /// <summary>
    /// The key of a value an addTimes part is multiplied by. The IAM's is always
    /// <see cref="Iam"/>, however a recipe writes its name, as the page treats it apart.
    /// </summary>
    public static string ForValue(string timesName)
    {
        string name = timesName.Trim();
        if (string.Equals(name, TableStacks.Iam, StringComparison.OrdinalIgnoreCase))
        {
            return Iam;
        }
        return "value:" + name;
    }

    /// <summary>
    /// The key of a part's axis that's typed in. The units are part of it, so the same thing in
    /// other units gets a box of its own, never one number taken two ways.
    /// </summary>
    public static string ForAxis(Axis axis)
    {
        string units = axis.Units.Trim();
        if (!string.IsNullOrWhiteSpace(axis.LogParam))
        {
            return $"axis:log:{axis.LogParam.Trim()}:{units}";
        }
        return $"axis:name:{axis.Name.Trim()}:{units}";
    }

    public static bool IsIam(string key) => Same(key, Iam);

    /// <summary>
    /// Whether it's the key of a value an addTimes part is multiplied by, not of an axis.
    /// </summary>
    public static bool IsValue(string key) => key.StartsWith("value:", StringComparison.OrdinalIgnoreCase);

    public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Works out which boxes a combined table needs, and where each one starts.
/// </summary>
/// <remarks>
/// A box starts where its part does least, so the grid shows the base as near as can be to how
/// it is with that compensation doing nothing (a warm engine, say). Doing nothing is 0 for a part
/// that's added (or added as a percentage), and 1 for one that multiplies. For each label along
/// the typed axis, the part's cells along that label are looked at, and the biggest distance from
/// doing nothing counts. The label where that's smallest is the start; on a tie, the highest
/// label. A part with two typed axes starts the one across the top first, then the one down the
/// side with the first at its start. When several parts share a box, the first part listed that
/// has it decides.
/// </remarks>
internal static class TypedBoxes
{
    /// <summary>
    /// The boxes the parts need, in the order the parts are listed, each once.
    /// </summary>
    public static List<TypedBox> For(RomImage rom, IReadOnlyList<LinedUpPart> parts)
    {
        var boxes = new List<TypedBox>();
        foreach (LinedUpPart part in parts)
        {
            if (part.Way == PartWay.AddTimes && Find(boxes, TypedValueKeys.ForValue(part.Times!)) is null)
            {
                // All of it: for the IAM that's all of the advance.
                boxes.Add(new TypedBox(TypedValueKeys.ForValue(part.Times!), ValueName(part.Times!), "", 1));
            }
            if (part.AcrossTypedKey is not null && Find(boxes, part.AcrossTypedKey) is null)
            {
                boxes.Add(AcrossBox(rom, part, boxes));
            }
            if (part.DownTypedKey is not null && Find(boxes, part.DownTypedKey) is null)
            {
                boxes.Add(DownBox(rom, part, boxes));
            }
        }
        return boxes;
    }

    /// <summary>
    /// The name a value an addTimes part is multiplied by is shown with: "IAM" for the IAM,
    /// however a recipe writes it, and any other as written.
    /// </summary>
    public static string ValueName(string timesName)
    {
        if (TypedValueKeys.IsIam(TypedValueKeys.ForValue(timesName)))
        {
            return TableStacks.Iam;
        }
        return timesName.Trim();
    }

    /// <summary>
    /// The box with this key, ignoring capitals, or null.
    /// </summary>
    public static TypedBox? Find(IEnumerable<TypedBox> boxes, string key)
    {
        foreach (TypedBox box in boxes)
        {
            if (TypedValueKeys.Same(box.Key, key))
            {
                return box;
            }
        }
        return null;
    }

    private static TypedBox AcrossBox(RomImage rom, LinedUpPart part, List<TypedBox> boxes)
    {
        TableDefinition table = part.Table;
        List<double> cells = rom.ReadAllValues(table.Cells!);
        List<double> labels = CombinedTable.NumbersAlong(rom, table.XAxis!, table.SizeX, fromFile: false)!;
        List<double> rows = PlacesToLookAt(rom, table.YAxis, table.SizeY, part.DownTypedKey, boxes);

        var worst = new List<double>();
        for (int column = 0; column < table.SizeX; column++)
        {
            worst.Add(BiggestDistance(cells, table, [column], rows, DoingNothing(part.Way)));
        }
        return AxisBox(table.XAxis!, part.AcrossTypedKey!, labels, worst);
    }

    private static TypedBox DownBox(RomImage rom, LinedUpPart part, List<TypedBox> boxes)
    {
        TableDefinition table = part.Table;
        List<double> cells = rom.ReadAllValues(table.Cells!);
        List<double> labels = CombinedTable.NumbersAlong(rom, table.YAxis!, table.SizeY, fromFile: false)!;
        // A typed axis across the top already has its start by now, so it's looked at there.
        List<double> columns = PlacesToLookAt(rom, table.XAxis, table.SizeX, part.AcrossTypedKey, boxes);

        var worst = new List<double>();
        for (int row = 0; row < table.SizeY; row++)
        {
            worst.Add(BiggestDistance(cells, table, columns, [row], DoingNothing(part.Way)));
        }
        return AxisBox(table.YAxis!, part.DownTypedKey!, labels, worst);
    }

    private static TypedBox AxisBox(Axis axis, string key, List<double> labels, List<double> worst)
    {
        string name = string.IsNullOrWhiteSpace(axis.Name) ? axis.LogParam!.Trim() : axis.Name.Trim();
        // The box starts at the label as the axis shows it, so it reads the same in the box as
        // in the grid, not with a float's leftovers.
        double start = CombinedTable.LabelAsItReads(axis, StartLabel(labels, worst));
        return new TypedBox(key, name, axis.Units.Trim(), start);
    }

    /// <summary>
    /// The places along a part's other axis to look at, counted in its cells: just the place
    /// of its typed value when that's typed in and already has a start, or every cell along it.
    /// </summary>
    private static List<double> PlacesToLookAt(RomImage rom, Axis? axis, int size, string? typedKey, List<TypedBox> boxes)
    {
        TypedBox? box = typedKey is null ? null : Find(boxes, typedKey);
        if (box is not null)
        {
            List<double> labels = CombinedTable.LabelsAsTheyRead(axis!, CombinedTable.NumbersAlong(rom, axis!, size, fromFile: false)!);
            return [AxisPosition.Find(labels, box.Start)];
        }

        var places = new List<double>();
        for (int i = 0; i < size; i++)
        {
            places.Add(i);
        }
        return places;
    }

    // What a part's value is when it changes nothing.
    private static double DoingNothing(PartWay way) => way == PartWay.Multiply ? 1 : 0;

    /// <summary>
    /// The biggest distance from doing nothing among the part's values at these places. NaN if
    /// any of them isn't a number, so that label is never picked.
    /// </summary>
    private static double BiggestDistance(List<double> cells, TableDefinition table, List<double> columns, List<double> rows, double doingNothing)
    {
        double biggest = 0;
        foreach (double column in columns)
        {
            foreach (double row in rows)
            {
                double distance = Math.Abs(TableInterpolation.ValueAt(cells, table.SizeX, table.SizeY, column, row) - doingNothing);
                if (double.IsNaN(distance))
                {
                    return double.NaN;
                }
                biggest = Math.Max(biggest, distance);
            }
        }
        return biggest;
    }

    /// <summary>
    /// The label where the part does least: the smallest distance, and on a tie the highest
    /// label. Labels that aren't numbers, or where the part's values aren't, are skipped.
    /// </summary>
    private static double StartLabel(List<double> labels, List<double> worst)
    {
        int best = -1;
        for (int i = 0; i < labels.Count; i++)
        {
            if (!double.IsFinite(labels[i]) || double.IsNaN(worst[i]))
            {
                continue;
            }
            bool better = best < 0
                || worst[i] < worst[best]
                || (worst[i] == worst[best] && labels[i] > labels[best]);
            if (better)
            {
                best = i;
            }
        }
        if (best >= 0)
        {
            return labels[best];
        }
        return HighestLabel(labels);
    }

    // When no label can be picked by the part's values, a warm engine is still the best guess.
    private static double HighestLabel(List<double> labels)
    {
        double highest = double.NaN;
        foreach (double label in labels)
        {
            if (double.IsFinite(label) && (double.IsNaN(highest) || label > highest))
            {
                highest = label;
            }
        }
        // No label is a number at all: 0, as a number must be sent.
        return double.IsNaN(highest) ? 0 : highest;
    }
}

/// <summary>
/// Typed values as the page shows them: the IAM on the open ROM's own scale, and plain numbers.
/// </summary>
internal static class TypedValueText
{
    /// <summary>
    /// A typed value as it's kept turned into how the open ROM shows it: the IAM, kept as a
    /// share, times the IAM's top on this kind of ECU; any other value as it is.
    /// </summary>
    public static double Shown(string key, double kept, EcuKind kind)
    {
        if (TypedValueKeys.IsIam(key))
        {
            return kept * EcuKinds.IamTop(kind);
        }
        return kept;
    }

    /// <summary>
    /// A typed value as text: as many decimals as it needs, up to four.
    /// </summary>
    public static string Number(double value)
    {
        string text = value.ToString("0.####", CultureInfo.InvariantCulture);
        // A tiny negative value rounds to "-0", which should just be zero.
        return text == "-0" ? "0" : text;
    }

    /// <summary>
    /// "Coolant 90 C", or "IAM 16" for a value with no units.
    /// </summary>
    public static string NameAndValue(string name, double shown, string units)
    {
        string text = $"{name} {Number(shown)}";
        if (units.Length > 0)
        {
            text += " " + units;
        }
        return text;
    }

    /// <summary>
    /// "a", "a and b", or "a, b and c".
    /// </summary>
    public static string List(IReadOnlyList<string> items)
    {
        if (items.Count == 0)
        {
            return "";
        }
        if (items.Count == 1)
        {
            return items[0];
        }
        return string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];
    }
}
