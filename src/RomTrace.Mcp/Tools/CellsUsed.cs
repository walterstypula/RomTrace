using RomTrace.AgentRom;
using RomTrace.Trace;

namespace RomTrace.Mcp.Tools;

/// <summary>
/// Puts a log's rows and knocks in a table's cells, and keeps what was logged in each.
/// </summary>
internal sealed class CellsUsed
{
    private readonly int _sizeX;
    private readonly int _columnCount;
    private readonly TableTrace _trace;
    private readonly CellUsed?[] _cells;    // row by row; null for one nothing fell in

    /// <param name="columnCount">how many of the log's columns to sum up in each cell</param>
    public CellsUsed(TableShape shape, int columnCount)
    {
        _sizeX = shape.SizeX;
        _columnCount = columnCount;
        // Only the axes place a row, so what the cells themselves hold isn't needed.
        _trace = new TableTrace(shape.SizeX, shape.SizeY, shape.X, shape.Y, valueLogParam: null, valueUnits: "");
        _cells = new CellUsed?[shape.SizeX * shape.SizeY];
    }

    public int RowsPlaced { get; private set; }

    public int KnocksPlaced { get; private set; }

    /// <summary>
    /// Counts a row in its cell, unless a value that places it has no reading.
    /// </summary>
    /// <param name="knockReading">the row's reading of the column the worst knock is taken from</param>
    /// <param name="readings">its readings of the columns to sum up</param>
    public void AddRow(IReadOnlyList<LiveValue> row, double? knockReading, IReadOnlyList<double?> readings)
    {
        TracePoint? point = _trace.Add(row);
        if (point is null)
        {
            return;
        }
        RowsPlaced++;
        CellUsed cell = CellAt(point);
        cell.Rows = _trace.Hits[point.Row * _sizeX + point.Column];
        cell.AddKnockReading(knockReading);
        for (int i = 0; i < readings.Count; i++)
        {
            cell.Columns[i].Add(readings[i]);
        }
    }

    /// <summary>
    /// Counts a knock in its cell. One heard just as a reading was missed is placed by the reading
    /// before, so its cell can have a knock and no rows.
    /// </summary>
    public void AddKnock(KnockEvent knock, double? knockReading)
    {
        TracePoint? point = _trace.Locate(knock.Values);
        if (point is null)
        {
            return;
        }
        KnocksPlaced++;
        CellUsed cell = CellAt(point);
        cell.Knocks++;
        cell.AddKnockReading(knockReading);
    }

    /// <summary>
    /// The cells with rows or knock, from the top left, row by row.
    /// </summary>
    public List<CellUsed> InOrder()
    {
        var used = new List<CellUsed>();
        foreach (CellUsed? cell in _cells)
        {
            if (cell is not null)
            {
                used.Add(cell);
            }
        }
        return used;
    }

    private CellUsed CellAt(TracePoint point)
    {
        int index = point.Row * _sizeX + point.Column;
        CellUsed? cell = _cells[index];
        if (cell is null)
        {
            // The agent counts cells from 1.
            cell = new CellUsed(point.Column + 1, point.Row + 1, _columnCount);
            _cells[index] = cell;
        }
        return cell;
    }
}

/// <summary>
/// One cell, and what was logged in it.
/// </summary>
internal sealed class CellUsed
{
    public CellUsed(int x, int y, int columnCount)
    {
        X = x;
        Y = y;
        for (int i = 0; i < columnCount; i++)
        {
            Columns.Add(new ReadingsSummary());
        }
    }

    public int X { get; }
    public int Y { get; }
    public int Rows { get; set; }
    public int Knocks { get; set; }

    /// <summary>The lowest knock reading, or null if there was none.</summary>
    public double? WorstKnock { get; private set; }

    public List<ReadingsSummary> Columns { get; } = [];

    public void AddKnockReading(double? reading)
    {
        if (reading is not null && (WorstKnock is null || reading < WorstKnock))
        {
            WorstKnock = reading;
        }
    }
}

/// <summary>
/// The min, average and max of one column's readings. All null while there are none.
/// </summary>
internal sealed class ReadingsSummary
{
    private int _count;
    private double _sum;

    public double? Min { get; private set; }
    public double? Max { get; private set; }
    public double? Average => _count == 0 ? null : _sum / _count;

    public void Add(double? reading)
    {
        // A missed reading isn't a 0.
        if (reading is not double number)
        {
            return;
        }
        _count++;
        _sum += number;
        Min = Min is double min ? Math.Min(min, number) : number;
        Max = Max is double max ? Math.Max(max, number) : number;
    }
}
