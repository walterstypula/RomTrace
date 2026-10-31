using SsmLogger.Trace;

namespace SsmLogger.RomEditor;

/// <summary>
/// Follows the car across the table being shown on the ROM tab, and counts its heat map and knocks.
/// </summary>
/// <remarks>
/// Rows of values come in on the logger's reader thread (or the replay's), while the table
/// being shown is changed by the ROM tab's commands. So everything here is done under one lock.
/// Each row is answered with a <see cref="RomTraceMessage"/>, through the send given when this
/// was made.
/// </remarks>
internal sealed class OpenTableTrace(Action<RomMessage> send)
{
    private readonly object _lock = new();
    private TracedTable? _traced;           // null when no table is shown, or it's a switch
    private IReadOnlyList<LogRows> _replayedLogs = []; // the logs being replayed

    /// <summary>
    /// Starts following the car across the table being shown. After a change to the same
    /// table, it carries on with the new axis values, keeping its heat map.
    /// </summary>
    /// <param name="romNumber">which ROM the table is in, so a table of the same name in another ROM counts as another</param>
    /// <param name="name">the name of the table being shown: this one's, or a combined table's</param>
    /// <param name="table">the table whose axes the car is followed across</param>
    public void Follow(int romNumber, string name, RomImage rom, TableDefinition table)
    {
        if (table.Kind == TableKind.Switch)
        {
            Stop();
            return;
        }

        TracedAxis? x = TracedAxisFor(rom, table.XAxis);
        TracedAxis? y = TracedAxisFor(rom, table.YAxis);
        lock (_lock)
        {
            if (_traced is not null && _traced.RomNumber == romNumber && _traced.Name == name)
            {
                _traced.Trace.ChangeAxes(x, y);
                return;
            }

            string units = table.Cells?.Scaling.Units ?? "";
            var trace = new TableTrace(table.SizeX, table.SizeY, x, y, table.LogParam, units);
            CountReplayedRows(trace);
            _traced = new TracedTable(romNumber, name, trace);
        }
    }

    /// <summary>
    /// For when no table is shown.
    /// </summary>
    public void Stop()
    {
        lock (_lock)
        {
            _traced = null;
        }
    }

    public void ResetHeatMap()
    {
        lock (_lock)
        {
            if (_traced is not null)
            {
                _traced.Trace.ResetCounts();
                // While replaying, the heat map is just the logs, as it is for any table opened.
                CountReplayedRows(_traced.Trace);
            }
        }
    }

    /// <summary>
    /// Shows where a row of values puts the car in the table being shown, with the row's values
    /// in the order to show them by it.
    /// </summary>
    /// <param name="countInHeatMap">
    /// false for a row of a log being replayed: the heat map already has every row of the logs.
    /// </param>
    public void ShowRow(IReadOnlyList<LiveValue> row, bool countInHeatMap)
    {
        RomTraceMessage message;
        lock (_lock)
        {
            if (_traced is null)
            {
                return;
            }
            TableTrace trace = _traced.Trace;
            TracePoint? point;
            if (countInHeatMap)
            {
                point = trace.Add(row);
            }
            else
            {
                point = trace.Locate(row);
            }
            // The counts are copied: the next row changes them while this message waits to be sent.
            message = new RomTraceMessage(_traced.RomNumber, _traced.Name, point, trace.Hits.ToList(), trace.Knocks.ToList(), trace.InTableOrder(row));
        }
        // Sent outside the lock, so a slow page can't hold up the next row.
        send(message);
    }

    /// <summary>
    /// The logs opened for replaying, all their rows counted in the heat map of each table
    /// shown from now on. An empty list (the replay closed) starts the heat map again, for
    /// live values.
    /// </summary>
    public void UseReplayedLogs(IReadOnlyList<LogRows> logs)
    {
        RomTraceMessage message;
        lock (_lock)
        {
            _replayedLogs = logs;
            if (_traced is null)
            {
                return;
            }
            _traced.Trace.ResetCounts();
            CountReplayedRows(_traced.Trace);
            // Sent with no place and no values, so the page shows the new heat map straight away.
            message = new RomTraceMessage(_traced.RomNumber, _traced.Name, null, _traced.Trace.Hits.ToList(), _traced.Trace.Knocks.ToList(), []);
        }
        send(message);
    }

    // Only called while holding _lock.
    private void CountReplayedRows(TableTrace trace)
    {
        foreach (LogRows log in _replayedLogs)
        {
            trace.StartNewLog();
            foreach (IReadOnlyList<LiveValue> row in log.Rows)
            {
                trace.Add(row);
            }
        }
    }

    // What the trace needs to know about an axis. One with fixed labels has no values to follow.
    private static TracedAxis? TracedAxisFor(RomImage rom, Axis? axis)
    {
        if (axis is null)
        {
            return null;
        }
        List<double> values = axis.Values is null ? [] : rom.ReadAllValues(axis.Values);
        return new TracedAxis(axis.LogParam, axis.Units, values);
    }

    /// <summary>
    /// The table the car is being followed across, and which ROM it's in.
    /// </summary>
    private sealed record TracedTable(int RomNumber, string Name, TableTrace Trace);
}
