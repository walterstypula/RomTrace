namespace SsmLogger.Trace;

/// <summary>
/// What a table's axis follows, so the trace can tell where the car is along it.
/// </summary>
/// <param name="LogParam">the logger parameter the axis follows, e.g. "P8" for engine speed, or null for none</param>
/// <param name="Units">the units the table uses for it, e.g. "rpm"</param>
/// <param name="Labels">the axis's values, in order; empty for an axis with fixed labels (like "Low" and "High"), which can't be followed</param>
public sealed record TracedAxis(string? LogParam, string Units, IReadOnlyList<double> Labels);

/// <summary>
/// Where a row of live values puts the car in a table.
/// </summary>
/// <param name="X">the place across, counted in columns: 1.5 is halfway between the second and third</param>
/// <param name="Y">the place down, counted in rows the same way</param>
/// <param name="Column">the nearest column</param>
/// <param name="Row">the nearest row</param>
public sealed record TracePoint(double X, double Y, int Column, int Row);

/// <summary>
/// Follows the car across one table, from rows of live values: where it is now, how many rows
/// have fallen in each cell (the heat map), and how often the ECU heard knock in each cell.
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
    private readonly int[] _knocks;    // knocks heard in each cell, the same way
    private readonly KnockWatcher _knockWatcher = new();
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
        _knocks = new int[sizeX * sizeY];
    }

    /// <summary>
    /// How many rows have fallen in each cell, row by row like the cells.
    /// </summary>
    public IReadOnlyList<int> Hits => _hits;

    /// <summary>
    /// How many times the ECU heard knock in each cell, row by row like the cells.
    /// </summary>
    public IReadOnlyList<int> Knocks => _knocks;

    /// <summary>
    /// Puts in the axes' new values, after one was changed. The heat map is kept.
    /// </summary>
    public void ChangeAxes(TracedAxis? x, TracedAxis? y)
    {
        _x = x;
        _y = y;
    }

    /// <summary>
    /// Starts the heat map and the knocks again.
    /// </summary>
    public void ResetCounts()
    {
        Array.Clear(_hits);
        Array.Clear(_knocks);
        _knockWatcher.Forget();
    }

    /// <summary>
    /// For when the next row is the first of another log: it isn't compared with the row
    /// before, from the log before, to tell whether the ECU heard knock.
    /// </summary>
    public void StartNewLog()
    {
        _knockWatcher.Forget();
    }

    /// <summary>
    /// Where this row of live values puts the car in the table, and counts it in the heat map,
    /// and in the knocks if the ECU has just heard knock. Null when it can't be told: an axis
    /// follows nothing, or its value isn't in the row.
    /// </summary>
    public TracePoint? Add(IReadOnlyList<LiveValue> row)
    {
        TracePoint? point = Locate(row);
        // Every row is watched, even one that doesn't say where the car is, so each row is
        // compared with the one just before it.
        bool heardKnock = _knockWatcher.HeardKnock(row);
        if (point is not null)
        {
            int cell = point.Row * _sizeX + point.Column;
            _hits[cell]++;
            if (heardKnock)
            {
                _knocks[cell]++;
            }
        }
        return point;
    }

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
        AddOnce(ordered, added, row, IndexOfValue(row, _x?.LogParam, _x?.Units ?? ""));
        AddOnce(ordered, added, row, IndexOfValue(row, _y?.LogParam, _y?.Units ?? ""));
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
        if (axis is null || axis.Labels.Count != size)
        {
            return false;
        }

        int index = IndexOfValue(row, axis.LogParam, axis.Units);
        if (index < 0)
        {
            return false;
        }
        double? number = row[index].Number;
        if (number is null)
        {
            return false;
        }
        position = AxisPosition.Find(axis.Labels, number.Value);
        return true;
    }

    // Where the row has the value of this logger parameter, in units the table accepts.
    // -1 when it hasn't.
    private static int IndexOfValue(IReadOnlyList<LiveValue> row, string? logParam, string units)
    {
        if (logParam is null)
        {
            return -1;
        }
        for (int i = 0; i < row.Count; i++)
        {
            if (row[i].Id == logParam && UnitsMatch.Matches(units, row[i].Units))
            {
                return i;
            }
        }
        return -1;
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
