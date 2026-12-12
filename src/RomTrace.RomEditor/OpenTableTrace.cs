using System.Globalization;
using RomTrace.Trace;

namespace RomTrace.RomEditor;

/// <summary>
/// Follows the car across the table being shown on the ROM tab, counts its heat map, and shows
/// where the ECU heard knock in it.
/// </summary>
/// <remarks>
/// Rows of values come in on the logger's reader thread (or the replay's), while the table
/// being shown is changed by the ROM tab's commands. So everything here is done under one lock.
/// Each row is answered with a <see cref="RomTraceMessage"/>, through the send given when this
/// was made. Knocks are kept from every live row, whatever table is shown (or none), and even
/// while logs are being replayed, so a table opened after a drive still shows them. They're
/// sent in a <see cref="RomKnocksMessage"/> each time a table is drawn, and when they change.
/// </remarks>
internal sealed class OpenTableTrace(Action<RomMessage> send, Func<KnockSettings> knockSettings, TimeProvider clock)
{
    // The most knocks in a cell described in full: the page shows only the latest few.
    private const int KnocksToDescribe = 5;

    // Live rows come several times a second. A longer gap means RomTrace was disconnected or
    // nothing was ticked, so the next row isn't compared with the last one before the gap.
    private static readonly TimeSpan GapBetweenDrives = TimeSpan.FromSeconds(5);

    private readonly object _lock = new();
    private TracedTable? _traced;           // null when no table is shown, or it's a switch
    private IReadOnlyList<LogRows> _replayedLogs = []; // the logs being replayed
    private readonly KnockCollector _liveKnocks = new();     // from live values, since RomTrace started or the last reset
    private IReadOnlyList<KnockEvent> _replayedKnocks = [];  // from the logs being replayed
    private DateTimeOffset? _lastLiveRowTime;                // null before the first live row
    // The version of the last RomKnocksMessage made. It starts from the time now, in
    // milliseconds, so after RomTrace restarts the versions carry on above the ones an open
    // page already has, and that page doesn't ignore the new messages.
    private long _knocksVersion = clock.GetUtcNow().ToUnixTimeMilliseconds();

    /// <summary>
    /// Starts following the car across the table being shown. After a change to the same
    /// table, it carries on with the new axis values, keeping its heat map.
    /// </summary>
    /// <param name="romNumber">which ROM the table is in, so a table of the same name in another ROM counts as another</param>
    /// <param name="name">the name of the table being shown: this one's, or a combined table's</param>
    /// <param name="table">the table whose axes the car is followed across</param>
    /// <param name="notes">what to say about following the car along its axes, as far as is known before any values are read</param>
    public void Follow(int romNumber, string name, RomImage rom, TableDefinition table, FollowNotes notes)
    {
        if (table.Kind == TableKind.Switch)
        {
            Stop();
            return;
        }

        TracedAxis? x = TracedAxisFor(rom, table.XAxis);
        TracedAxis? y = TracedAxisFor(rom, table.YAxis);
        RomKnocksMessage knocks;
        lock (_lock)
        {
            if (_traced is not null && _traced.RomNumber == romNumber && _traced.Name == name)
            {
                _traced.Trace.ChangeAxes(x, y);
                _traced = _traced with { X = x, Y = y, Notes = notes };
            }
            else
            {
                string units = table.Cells?.Scaling.Units ?? "";
                var trace = new TableTrace(table.SizeX, table.SizeY, x, y, table.LogParam, units);
                CountReplayedRows(trace);
                _traced = new TracedTable(romNumber, name, trace, x, y, notes);
            }
            // Another table, or this one drawn again after a change that may have moved its
            // axis values: either way the knocks can fall in other cells.
            knocks = BuildKnocksMessage(_traced);
        }
        send(knocks);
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

    /// <summary>
    /// Starts the heat map again, and forgets the knocks heard so far. While replaying, both
    /// are just the logs, so nothing changes.
    /// </summary>
    public void ResetHeatMap()
    {
        RomKnocksMessage? knocks = null;
        lock (_lock)
        {
            if (_replayedLogs.Count == 0)
            {
                _liveKnocks.Clear();
            }
            if (_traced is not null)
            {
                _traced.Trace.ResetHits();
                // While replaying, the heat map is just the logs, as it is for any table opened.
                CountReplayedRows(_traced.Trace);
                knocks = BuildKnocksMessage(_traced);
            }
        }
        if (knocks is not null)
        {
            send(knocks);
        }
    }

    /// <summary>
    /// Shows where a row of live values puts the car in the table being shown, with the row's
    /// values in the order to show them by it, and watches it for knock.
    /// </summary>
    public void ShowLiveRow(IReadOnlyList<LiveValue> row)
    {
        RomTraceMessage message;
        RomKnocksMessage? knocks = null;
        lock (_lock)
        {
            // Every live row is watched for knock, even with no table shown.
            bool heardKnock = WatchForKnock(row);
            if (_traced is null)
            {
                return;
            }
            TableTrace trace = _traced.Trace;
            TracePoint? point = trace.Add(row);
            FollowNotes notes = NotesForRow(_traced, row, replayed: false);
            // The hits are copied: the next row changes them while this message waits to be sent.
            message = new RomTraceMessage(_traced.RomNumber, _traced.Name, point, trace.Hits.ToList(), trace.InTableOrder(row), notes.X, notes.Y);
            if (heardKnock)
            {
                knocks = BuildKnocksMessage(_traced);
            }
        }
        // Sent outside the lock, so a slow page can't hold up the next row.
        send(message);
        if (knocks is not null)
        {
            send(knocks);
        }
    }

    /// <summary>
    /// Watches a row of live values for knock, while logs are being replayed on the table
    /// instead. A knock heard now shows once the replay is closed.
    /// </summary>
    public void WatchLiveRow(IReadOnlyList<LiveValue> row)
    {
        lock (_lock)
        {
            WatchForKnock(row);
        }
    }

    /// <summary>
    /// Shows where a row of a log being replayed puts the car in the table being shown. It isn't
    /// counted in the heat map or watched for knock: they already have every row of the logs.
    /// </summary>
    public void ShowReplayedRow(IReadOnlyList<LiveValue> row)
    {
        RomTraceMessage message;
        lock (_lock)
        {
            if (_traced is null)
            {
                return;
            }
            TableTrace trace = _traced.Trace;
            TracePoint? point = trace.Locate(row);
            FollowNotes notes = NotesForRow(_traced, row, replayed: true);
            message = new RomTraceMessage(_traced.RomNumber, _traced.Name, point, trace.Hits.ToList(), trace.InTableOrder(row), notes.X, notes.Y);
        }
        send(message);
    }

    /// <summary>
    /// The logs opened for replaying, all their rows counted in the heat map and the knocks of
    /// each table shown from now on. An empty list (the replay closed) starts the heat map
    /// again, for live values, and brings back the knocks heard live.
    /// </summary>
    public void UseReplayedLogs(IReadOnlyList<LogRows> logs)
    {
        RomTraceMessage message;
        RomKnocksMessage knocks;
        lock (_lock)
        {
            _replayedLogs = logs;
            _replayedKnocks = KnocksIn(logs, knockSettings());
            if (_traced is null)
            {
                return;
            }
            _traced.Trace.ResetHits();
            CountReplayedRows(_traced.Trace);
            // Sent with no place and no values, so the page shows the new heat map straight away.
            // No row has been looked at, so the notes are the ones known without any.
            message = new RomTraceMessage(_traced.RomNumber, _traced.Name, null, _traced.Trace.Hits.ToList(), [],
                _traced.Notes.X, _traced.Notes.Y);
            knocks = BuildKnocksMessage(_traced);
        }
        send(message);
        send(knocks);
    }

    /// <summary>
    /// For when the user has changed which values say the ECU heard knock, or which to show with
    /// it. The logs being replayed are looked through again; knocks already heard live stay.
    /// </summary>
    public void KnockSettingsChanged()
    {
        RomKnocksMessage? knocks = null;
        lock (_lock)
        {
            _replayedKnocks = KnocksIn(_replayedLogs, knockSettings());
            if (_traced is not null)
            {
                knocks = BuildKnocksMessage(_traced);
            }
        }
        if (knocks is not null)
        {
            send(knocks);
        }
    }

    /// <summary>
    /// The knocks in the table being shown, for a page that has just connected. Null when no
    /// table is shown.
    /// </summary>
    public RomKnocksMessage? CurrentKnocks()
    {
        lock (_lock)
        {
            return _traced is null ? null : BuildKnocksMessage(_traced);
        }
    }

    // Looks at a live row for knock, and returns whether the ECU heard it. Only called while
    // holding _lock.
    private bool WatchForKnock(IReadOnlyList<LiveValue> row)
    {
        // The gap is measured in UTC, so the clocks changing for summer time isn't taken for one.
        DateTimeOffset now = clock.GetUtcNow();
        if (_lastLiveRowTime is not null && now - _lastLiveRowTime.Value > GapBetweenDrives)
        {
            _liveKnocks.StartNewLog();
        }
        _lastLiveRowTime = now;
        string when = clock.GetLocalNow().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        return _liveKnocks.Add(row, when, knockSettings());
    }

    // What to say about each axis after a row of values: why the row doesn't place the car along
    // it, or anything to know when it does. Only called while holding _lock.
    private static FollowNotes NotesForRow(TracedTable traced, IReadOnlyList<LiveValue> row, bool replayed)
    {
        LiveValue? xValue = traced.Trace.ValueAlongX(row);
        FollowNote? x = traced.Trace.CanPlaceAlongX(row)
            ? AxisFollowing.NoteWhenPlaced(traced.X, xValue)
            : AxisFollowing.NoteForRow(traced.X, traced.Notes.X, xValue, replayed);

        LiveValue? yValue = traced.Trace.ValueAlongY(row);
        FollowNote? y = traced.Trace.CanPlaceAlongY(row)
            ? AxisFollowing.NoteWhenPlaced(traced.Y, yValue)
            : AxisFollowing.NoteForRow(traced.Y, traced.Notes.Y, yValue, replayed);
        return new FollowNotes(x, y);
    }

    // Only called while holding _lock.
    private void CountReplayedRows(TableTrace trace)
    {
        foreach (LogRows log in _replayedLogs)
        {
            foreach (IReadOnlyList<LiveValue> row in log.Rows)
            {
                trace.Add(row);
            }
        }
    }

    // The cells of the table where the ECU heard knock, each with how many times and the latest
    // few knocks in it. Only knocks read with the values the table's axes follow can be placed.
    // Only called while holding _lock.
    private RomKnocksMessage BuildKnocksMessage(TracedTable traced)
    {
        IReadOnlyList<KnockEvent> events = _replayedLogs.Count > 0 ? _replayedKnocks : _liveKnocks.Events;
        KnockSettings settings = knockSettings();

        // The cells in the order their latest knock was heard, newest first.
        var cells = new List<KnockCell>();
        var cellsByPlace = new Dictionary<(int Column, int Row), KnockCell>();
        for (int i = events.Count - 1; i >= 0; i--)
        {
            KnockEvent knock = events[i];
            TracePoint? point = traced.Trace.Locate(knock.Values);
            if (point is null)
            {
                continue;
            }
            if (!cellsByPlace.TryGetValue((point.Column, point.Row), out KnockCell? cell))
            {
                cell = new KnockCell(point.Column, point.Row);
                cellsByPlace.Add((point.Column, point.Row), cell);
                cells.Add(cell);
            }
            cell.Count++;
            if (cell.Latest.Count < KnocksToDescribe)
            {
                cell.Latest.Add(new KnockDetail(knock.When, ValuesToShow(traced.Trace, knock, settings)));
            }
        }

        var marks = new List<KnockMark>();
        foreach (KnockCell cell in cells)
        {
            marks.Add(new KnockMark(cell.Column, cell.Row, cell.Count, cell.Latest));
        }
        _knocksVersion++;
        return new RomKnocksMessage(traced.RomNumber, traced.Name, _knocksVersion, marks);
    }

    // The table's own values first, then the knock values and the others the user asked to see
    // with each knock.
    private static List<LiveValue> ValuesToShow(TableTrace trace, KnockEvent knock, KnockSettings settings)
    {
        var shown = new List<LiveValue>();
        List<LiveValue> ordered = trace.InTableOrder(knock.Values);
        for (int i = 0; i < ordered.Count; i++)
        {
            if (trace.Follows(ordered, i) || settings.IsWorthShowing(ordered[i].Name))
            {
                shown.Add(ordered[i]);
            }
        }
        return shown;
    }

    // Every knock in the logs. Each log is watched on its own, so the end of one log is never
    // compared with the start of the next.
    private static List<KnockEvent> KnocksIn(IReadOnlyList<LogRows> logs, KnockSettings settings)
    {
        var collector = new KnockCollector();
        foreach (LogRows log in logs)
        {
            collector.StartNewLog();
            for (int i = 0; i < log.Rows.Count; i++)
            {
                TimeSpan time = log.Times[i];
                collector.Add(log.Rows[i], $"{log.File} at {(int)time.TotalMinutes}:{time.Seconds:00}", settings);
            }
        }
        return collector.Events.ToList();
    }

    // What the trace needs to know about an axis. One with fixed labels has no values to follow.
    // Its name goes too, for an axis whose definition doesn't say which logged value it is.
    private static TracedAxis? TracedAxisFor(RomImage rom, Axis? axis)
    {
        if (axis is null)
        {
            return null;
        }
        List<double> values = axis.Values is null ? [] : rom.ReadAllValues(axis.Values);
        return new TracedAxis(axis.LogParam, axis.Name, axis.Units, values);
    }

    /// <summary>
    /// The table the car is being followed across, which ROM it's in, its axes, and what was
    /// said about following them when it was shown.
    /// </summary>
    private sealed record TracedTable(int RomNumber, string Name, TableTrace Trace, TracedAxis? X, TracedAxis? Y, FollowNotes Notes);

    /// <summary>
    /// A cell where knock was heard, while the knocks message is being built.
    /// </summary>
    private sealed class KnockCell(int column, int row)
    {
        public int Column { get; } = column;
        public int Row { get; } = row;
        public int Count { get; set; }
        public List<KnockDetail> Latest { get; } = [];
    }
}
