using System.Globalization;
using RomTrace.Trace;

namespace RomTrace.RomEditor;

/// <summary>
/// Follows the car across every table open on the ROM tab, counting a heat map for each, and
/// shows where it is, and where the ECU heard knock, in the one in front.
/// </summary>
/// <remarks>
/// Rows of values come in on the logger's reader thread (or the replay's), while the open
/// tables are changed by the ROM tab's commands. So everything here is done under one lock.
/// Nothing is sent, and no ROM is read, while holding it: either could keep the reader waiting.
/// <para>
/// Each live row is counted in every open table, but answered with a
/// <see cref="RomTraceMessage"/> for the front one only, through the send given when this was
/// made. Knocks are kept from every live row, whatever tables are open (or none), and even
/// while logs are being replayed, so a table opened after a drive still shows them. They're
/// sent in a <see cref="RomKnocksMessage"/> each time a table is drawn, and when they change.
/// </para>
/// </remarks>
internal sealed class OpenTableTrace(Action<RomMessage> send, Func<KnockSettings> knockSettings, TimeProvider clock)
{
    // The most knocks in a cell described in full: the page shows only the latest few.
    private const int KnocksToDescribe = 5;

    // Live rows come several times a second. A longer gap means RomTrace was disconnected or
    // nothing was ticked, so the next row isn't compared with the last one before the gap.
    private static readonly TimeSpan GapBetweenDrives = TimeSpan.FromSeconds(5);

    private readonly object _lock = new();
    private List<TracedTable> _tables = []; // one for each open table, apart from switches
    private TracedTable? _front;            // the one of them in front; null when no table is, or it's a switch
    private TableTrace? _heatMapGiven;      // the trace whose heat map NewHeatMap gave last
    private IReadOnlyList<LogRows> _replayedLogs = []; // the logs being replayed
    private readonly KnockCollector _liveKnocks = new();     // from live values, since RomTrace started or the last reset
    private IReadOnlyList<KnockEvent> _replayedKnocks = [];  // from the logs being replayed
    private DateTimeOffset? _lastLiveRowTime;                // null before the first live row
    // The version of the last RomKnocksMessage made. It starts from the time now, in
    // milliseconds, so after RomTrace restarts the versions carry on above the ones an open
    // page already has, and that page doesn't ignore the new messages.
    private long _knocksVersion = clock.GetUtcNow().ToUnixTimeMilliseconds();

    /// <summary>
    /// Follows the car across these tables, and no others. Ones already followed take their axis
    /// values as they are now, and keep their heat maps. One whose definition isn't the same any
    /// more starts again, as its cells may be others, or more or fewer.
    /// </summary>
    /// <param name="tables">every open table that has cells, so no switches</param>
    /// <param name="front">the name of the table in front, or null when none is open; a switch isn't in the list</param>
    public void Follow(IReadOnlyList<FollowedTable> tables, string? front)
    {
        RomKnocksMessage? knocks = null;
        lock (_lock)
        {
            var traced = new List<TracedTable>();
            foreach (FollowedTable table in tables)
            {
                traced.Add(TraceOf(table));
            }
            _tables = traced;
            _front = _tables.Find(table => table.Followed.Name == front);
            if (_front is not null)
            {
                CountReplayedRows(_front);
                // Another table, or this one drawn again after a change that may have moved its
                // axis values: either way the knocks can fall in other cells.
                knocks = BuildKnocksMessage(_front);
            }
        }
        if (knocks is not null)
        {
            send(knocks);
        }
    }

    /// <summary>
    /// The heat map of the table in front, the first time this is called since it came to the
    /// front or its heat map began. Null after that, or when there's no table in front to trace.
    /// </summary>
    public RomTraceMessage? NewHeatMap()
    {
        lock (_lock)
        {
            TableTrace? trace = _front?.Trace;
            bool alreadyGiven = trace == _heatMapGiven;
            _heatMapGiven = trace;
            return _front is null || alreadyGiven ? null : BuildHeatMapMessage(_front);
        }
    }

    /// <summary>
    /// The heat map of the table in front, for a page that has just connected. Null when
    /// there's no table in front to trace.
    /// </summary>
    public RomTraceMessage? CurrentHeatMap()
    {
        lock (_lock)
        {
            return _front is null ? null : BuildHeatMapMessage(_front);
        }
    }

    /// <summary>
    /// Starts the heat map of every open table again, and forgets the knocks heard so far. While
    /// replaying, both are just the logs, so nothing changes.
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
            StartHeatMapsAgain();
            if (_front is not null)
            {
                knocks = BuildKnocksMessage(_front);
            }
        }
        if (knocks is not null)
        {
            send(knocks);
        }
    }

    /// <summary>
    /// Counts a row of live values in every open table, shows where it puts the car in the one in
    /// front, with the row's values in the order to show them by it, and watches it for knock.
    /// </summary>
    public void ShowLiveRow(IReadOnlyList<LiveValue> row)
    {
        RomTraceMessage message;
        RomKnocksMessage? knocks = null;
        lock (_lock)
        {
            // Every live row is watched for knock, even with no table open.
            bool heardKnock = WatchForKnock(row);
            foreach (TracedTable table in _tables)
            {
                table.Trace.Add(row);
            }
            if (_front is null)
            {
                return;
            }
            message = BuildRowMessage(_front, row, replayed: false);
            if (heardKnock)
            {
                knocks = BuildKnocksMessage(_front);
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
    /// Shows where a row of a log being replayed puts the car in the table in front. It isn't
    /// counted in the heat map or watched for knock: they already have every row of the logs.
    /// </summary>
    public void ShowReplayedRow(IReadOnlyList<LiveValue> row)
    {
        RomTraceMessage message;
        lock (_lock)
        {
            if (_front is null)
            {
                return;
            }
            message = BuildRowMessage(_front, row, replayed: true);
        }
        send(message);
    }

    /// <summary>
    /// The logs opened for replaying, all their rows counted in the heat map and the knocks of
    /// each table shown from now on. An empty list (the replay closed) starts every heat map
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
            StartHeatMapsAgain();
            if (_front is null)
            {
                return;
            }
            message = BuildHeatMapMessage(_front);
            knocks = BuildKnocksMessage(_front);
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
            if (_front is not null)
            {
                knocks = BuildKnocksMessage(_front);
            }
        }
        if (knocks is not null)
        {
            send(knocks);
        }
    }

    /// <summary>
    /// The knocks in the table in front, for a page that has just connected. Null when there's
    /// no table in front to trace.
    /// </summary>
    public RomKnocksMessage? CurrentKnocks()
    {
        lock (_lock)
        {
            return _front is null ? null : BuildKnocksMessage(_front);
        }
    }

    // What to trace a table with: the trace it has already, so its heat map is kept, or a new one.
    // Only called while holding _lock.
    private TracedTable TraceOf(FollowedTable table)
    {
        TracedTable? traced = _tables.Find(t => t.Followed.RomNumber == table.RomNumber && t.Followed.Name == table.Name);
        if (traced is null || traced.Followed.Table != table.Table)
        {
            return new TracedTable(table);
        }
        traced.Trace.ChangeAxes(table.X, table.Y);
        traced.Followed = table;
        return traced;
    }

    // Empties every heat map. While replaying, the front one is then just the logs again, and
    // the ones behind are once they come to the front. Only called while holding _lock.
    private void StartHeatMapsAgain()
    {
        foreach (TracedTable table in _tables)
        {
            table.Trace.ResetHits();
            table.HasReplayedRows = false;
        }
        if (_front is not null)
        {
            CountReplayedRows(_front);
        }
    }

    // Where a row puts the car, with the heat map as it is now. Only called while holding _lock.
    private static RomTraceMessage BuildRowMessage(TracedTable table, IReadOnlyList<LiveValue> row, bool replayed)
    {
        TableTrace trace = table.Trace;
        FollowNotes notes = NotesForRow(table, row, replayed);
        // The hits are copied: the next row changes them while this message waits to be sent.
        return new RomTraceMessage(table.Followed.RomNumber, table.Followed.Name, trace.Locate(row), trace.Hits.ToList(),
            trace.InTableOrder(row), notes.X, notes.Y);
    }

    // The heat map with no place and no values, so the page shows it before the next row comes.
    // No row has been looked at, so the notes are the ones known without any. Only called while
    // holding _lock.
    private static RomTraceMessage BuildHeatMapMessage(TracedTable table)
    {
        FollowedTable followed = table.Followed;
        return new RomTraceMessage(followed.RomNumber, followed.Name, null, table.Trace.Hits.ToList(), [],
            followed.Notes.X, followed.Notes.Y);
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
            ? AxisFollowing.NoteWhenPlaced(traced.Followed.X, xValue)
            : AxisFollowing.NoteForRow(traced.Followed.X, traced.Followed.Notes.X, xValue, replayed);

        LiveValue? yValue = traced.Trace.ValueAlongY(row);
        FollowNote? y = traced.Trace.CanPlaceAlongY(row)
            ? AxisFollowing.NoteWhenPlaced(traced.Followed.Y, yValue)
            : AxisFollowing.NoteForRow(traced.Followed.Y, traced.Followed.Notes.Y, yValue, replayed);
        return new FollowNotes(x, y);
    }

    // Counts the logs being replayed in a table's heat map, unless they have been. It's done only
    // for the table in front: a long log takes a while, and counting it in every open table at
    // once would hold up the rows coming in. Only called while holding _lock.
    private void CountReplayedRows(TracedTable table)
    {
        if (table.HasReplayedRows)
        {
            return;
        }
        table.HasReplayedRows = true;
        foreach (LogRows log in _replayedLogs)
        {
            foreach (IReadOnlyList<LiveValue> row in log.Rows)
            {
                table.Trace.Add(row);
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
        return new RomKnocksMessage(traced.Followed.RomNumber, traced.Followed.Name, _knocksVersion, marks);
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

    /// <summary>
    /// An open table, its trace, and whether the logs being replayed are counted in it.
    /// </summary>
    private sealed class TracedTable(FollowedTable followed)
    {
        public FollowedTable Followed { get; set; } = followed;
        public TableTrace Trace { get; } = new(followed.Table.SizeX, followed.Table.SizeY, followed.X, followed.Y,
            followed.Table.LogParam, followed.Table.Cells?.Scaling.Units ?? "");
        public bool HasReplayedRows { get; set; }
    }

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

/// <summary>
/// An open table to follow the car across: which ROM it's in, its axes, and what there is to say
/// about following them as far as is known before any values are read.
/// </summary>
/// <param name="RomNumber">so a table of the same name in another ROM counts as another</param>
/// <param name="Name">this table's name, or a combined table's whose axes are this one's</param>
/// <param name="Table">the table whose axes the car is followed across</param>
internal sealed record FollowedTable(int RomNumber, string Name, TableDefinition Table, TracedAxis? X, TracedAxis? Y, FollowNotes Notes)
{
    /// <summary>
    /// Reads the table's axes from the ROM as it is now.
    /// </summary>
    public static FollowedTable Read(int romNumber, string name, RomImage rom, TableDefinition table, FollowNotes notes)
    {
        return new FollowedTable(romNumber, name, table, ReadAxis(rom, table.XAxis), ReadAxis(rom, table.YAxis), notes);
    }

    // What the trace needs to know about an axis. One with fixed labels has no values to follow.
    // Its name goes too, for an axis whose definition doesn't say which logged value it is.
    private static TracedAxis? ReadAxis(RomImage rom, Axis? axis)
    {
        if (axis is null)
        {
            return null;
        }
        List<double> values = axis.Values is null ? [] : rom.ReadAllValues(axis.Values);
        return new TracedAxis(axis.LogParam, axis.Name, axis.Units, values);
    }
}
