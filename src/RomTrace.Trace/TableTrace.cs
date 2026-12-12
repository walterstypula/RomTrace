namespace RomTrace.Trace;

/// <summary>
/// What a table's axis follows, so the trace can tell where the car is along it.
/// </summary>
/// <param name="LogParam">the logger parameter the axis follows, e.g. "P8" for engine speed, or null when the definition doesn't say</param>
/// <param name="Name">the axis's name, e.g. "Engine Speed": with no logger parameter, the logged value of this name is followed</param>
/// <param name="Units">the units the table uses for it, e.g. "rpm"</param>
/// <param name="Labels">the axis's values, in order; empty for an axis with fixed labels (like "Low" and "High"), which can't be followed</param>
public sealed record TracedAxis(string? LogParam, string Name, string Units, IReadOnlyList<double> Labels);

/// <summary>
/// Where a row of live values puts the car in a table.
/// </summary>
/// <param name="X">the place across, counted in columns: 1.5 is halfway between the second and third</param>
/// <param name="Y">the place down, counted in rows the same way</param>
/// <param name="Column">the nearest column</param>
/// <param name="Row">the nearest row</param>
public sealed record TracePoint(double X, double Y, int Column, int Row);

/// <summary>
/// Follows the car across one table, from rows of live values: where it is now, and how many
/// rows have fallen in each cell (the heat map).
/// </summary>
/// <remarks>
/// It isn't safe to use from two threads at once.
/// </remarks>
public sealed class TableTrace
{
    private readonly int _sizeX;
    private readonly int _sizeY;
    private readonly string? _valueLogParam;
    private readonly string _valueUnits;
    private readonly int[] _hits;      // rows that fell in each cell, row by row like the cells
    private TracedAxis? _x;
    private TracedAxis? _y;

    /// <param name="sizeX">the table's columns</param>
    /// <param name="sizeY">the table's rows</param>
    /// <param name="x">the axis across the top, or null if it has none</param>
    /// <param name="y">the axis down the side, or null if it has none</param>
    /// <param name="valueLogParam">the logger parameter that has the same value as the cells, or null</param>
    /// <param name="valueUnits">the units of the cells</param>
    public TableTrace(int sizeX, int sizeY, TracedAxis? x, TracedAxis? y, string? valueLogParam, string valueUnits)
    {
        _sizeX = sizeX;
        _sizeY = sizeY;
        _x = x;
        _y = y;
        _valueLogParam = valueLogParam;
        _valueUnits = valueUnits;
        _hits = new int[sizeX * sizeY];
    }

    /// <summary>
    /// How many rows have fallen in each cell, row by row like the cells.
    /// </summary>
    public IReadOnlyList<int> Hits => _hits;

    /// <summary>
    /// Puts in the axes' new values, after one was changed. The heat map is kept.
    /// </summary>
    public void ChangeAxes(TracedAxis? x, TracedAxis? y)
    {
        _x = x;
        _y = y;
    }

    /// <summary>
    /// Starts the heat map again.
    /// </summary>
    public void ResetHits()
    {
        Array.Clear(_hits);
    }

    /// <summary>
    /// Where this row of live values puts the car in the table, and counts it in the heat map.
    /// Null when it can't be told: an axis follows nothing, or its value isn't in the row.
    /// </summary>
    public TracePoint? Add(IReadOnlyList<LiveValue> row)
    {
        TracePoint? point = Locate(row);
        if (point is not null)
        {
            _hits[point.Row * _sizeX + point.Column]++;
        }
        return point;
    }

    /// <summary>
    /// Whether the row's value at <paramref name="index"/> is the one an axis follows, or the
    /// table's own value. The whole row is needed, as another value in it may be the one
    /// followed: a device's value with an axis's name isn't, when the ECU has one too.
    /// </summary>
    public bool Follows(IReadOnlyList<LiveValue> row, int index)
    {
        return index == IndexOfAxisValue(row, _x)
            || index == IndexOfAxisValue(row, _y)
            || index == IndexOfValue(row, _valueLogParam, _valueUnits);
    }

    /// <summary>
    /// Whether this row of live values says where the car is across the table.
    /// </summary>
    public bool CanPlaceAlongX(IReadOnlyList<LiveValue> row) => TryFindPosition(_x, _sizeX, row, out _);

    /// <summary>
    /// Whether this row of live values says where the car is down the table.
    /// </summary>
    public bool CanPlaceAlongY(IReadOnlyList<LiveValue> row) => TryFindPosition(_y, _sizeY, row, out _);

    /// <summary>
    /// The row's value that the axis across the top follows, which may have no number. Null when
    /// it isn't in the row, or no value places the car along the axis: one with fixed labels, or
    /// one cell long.
    /// </summary>
    public LiveValue? ValueAlongX(IReadOnlyList<LiveValue> row) => FindValue(_x, _sizeX, row);

    /// <summary>
    /// The same for the axis down the side.
    /// </summary>
    public LiveValue? ValueAlongY(IReadOnlyList<LiveValue> row) => FindValue(_y, _sizeY, row);

    /// <summary>
    /// Where this row of live values puts the car in the table, without counting it in the heat
    /// map. Null when it can't be told.
    /// </summary>
    public TracePoint? Locate(IReadOnlyList<LiveValue> row)
    {
        if (!TryFindPosition(_x, _sizeX, row, out double x))
        {
            return null;
        }
        if (!TryFindPosition(_y, _sizeY, row, out double y))
        {
            return null;
        }

        int column = (int)Math.Round(x, MidpointRounding.AwayFromZero);
        int rowNumber = (int)Math.Round(y, MidpointRounding.AwayFromZero);
        return new TracePoint(x, y, column, rowNumber);
    }

    /// <summary>
    /// The row's values in the order to show them by the table: what the axes follow first,
    /// then the table's own value, then everything else as it came.
    /// </summary>
    public List<LiveValue> InTableOrder(IReadOnlyList<LiveValue> row)
    {
        // What's been added is kept by its place in the row, not by what's in it: two
        // different values can read the same.
        var added = new bool[row.Count];
        var ordered = new List<LiveValue>();
        AddOnce(ordered, added, row, IndexOfAxisValue(row, _x));
        AddOnce(ordered, added, row, IndexOfAxisValue(row, _y));
        AddOnce(ordered, added, row, IndexOfValue(row, _valueLogParam, _valueUnits));
        for (int i = 0; i < row.Count; i++)
        {
            AddOnce(ordered, added, row, i);
        }
        return ordered;
    }

    // The place along one axis. An axis one cell long always has the car in that cell.
    private static bool TryFindPosition(TracedAxis? axis, int size, IReadOnlyList<LiveValue> row, out double position)
    {
        position = 0;
        if (size == 1)
        {
            return true;
        }
        double? number = FindValue(axis, size, row)?.Number;
        if (axis is null || number is null)
        {
            return false;
        }
        position = AxisPosition.Find(axis.Labels, number.Value);
        return true;
    }

    // The row's value that places the car along this axis. Null when it isn't in the row, the
    // axis has no number for each cell to place it by, or it's one cell long and needs no value.
    private static LiveValue? FindValue(TracedAxis? axis, int size, IReadOnlyList<LiveValue> row)
    {
        if (size == 1 || axis is null || axis.Labels.Count != size)
        {
            return null;
        }
        int index = IndexOfAxisValue(row, axis);
        return index < 0 ? null : row[index];
    }

    // Where the row has the value this axis follows, in units the table accepts. -1 when it
    // hasn't, or there's no axis. When it's found by name, a device can have a value of the
    // same name as the ECU's: the ECU's is used, as that's the one ticked for the table, and a
    // device's only when the ECU has none.
    private static int IndexOfAxisValue(IReadOnlyList<LiveValue> row, TracedAxis? axis)
    {
        for (int i = 0; i < row.Count; i++)
        {
            if (IsFromTheEcu(row[i]) && IsAxisValue(row[i], axis))
            {
                return i;
            }
        }
        for (int i = 0; i < row.Count; i++)
        {
            if (!IsFromTheEcu(row[i]) && IsAxisValue(row[i], axis))
            {
                return i;
            }
        }
        return -1;
    }

    // Only the ECU's values have an ID; a device's have none.
    private static bool IsFromTheEcu(LiveValue value)
    {
        return value.Id.Length > 0;
    }

    // Where the row has the value of this logger parameter, in units the table accepts.
    // -1 when it hasn't.
    private static int IndexOfValue(IReadOnlyList<LiveValue> row, string? logParam, string units)
    {
        for (int i = 0; i < row.Count; i++)
        {
            if (IsValueOf(row[i], logParam, units))
            {
                return i;
            }
        }
        return -1;
    }

    // Whether the value is the one this axis follows, in units the table accepts. The logger
    // parameter the definition gives always wins. Only when it gives none is the value found by
    // the axis's name, as that's all such a definition says about it.
    private static bool IsAxisValue(LiveValue value, TracedAxis? axis)
    {
        if (axis is null)
        {
            return false;
        }
        if (!string.IsNullOrWhiteSpace(axis.LogParam))
        {
            return IsValueOf(value, axis.LogParam, axis.Units);
        }
        return NameMatch.Matches(axis.Name, value.Name) && UnitsMatch.Matches(axis.Units, value.Units);
    }

    // Whether the value is this logger parameter's, in units the table accepts. One from a log
    // that could be this parameter's or another's counts.
    private static bool IsValueOf(LiveValue value, string? logParam, string units)
    {
        if (logParam is null)
        {
            return false;
        }
        bool isParameter = value.Id == logParam || value.OtherIds.Contains(logParam);
        return isParameter && UnitsMatch.Matches(units, value.Units);
    }

    // Adds the row's value at index, unless it's been added already (or index is -1).
    private static void AddOnce(List<LiveValue> ordered, bool[] added, IReadOnlyList<LiveValue> row, int index)
    {
        if (index >= 0 && !added[index])
        {
            ordered.Add(row[index]);
            added[index] = true;
        }
    }
}
