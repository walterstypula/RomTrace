namespace RomTrace.Trace;

/// <summary>
/// Keeps every time the ECU heard knock, from a stream of rows of values, whatever table is
/// being shown. Any table can then show where each knock happened in it.
/// </summary>
/// <remarks>
/// It isn't safe to use from two threads at once.
/// </remarks>
public sealed class KnockCollector
{
    private readonly KnockWatcher _watcher = new();
    private readonly List<KnockEvent> _events = [];
    // The latest reading of each value that had a number, for a row where one has none (a
    // missed reading).
    private readonly Dictionary<string, LiveValue> _lastRead = [];

    /// <summary>
    /// Every knock so far, oldest first.
    /// </summary>
    public IReadOnlyList<KnockEvent> Events => _events;

    /// <summary>
    /// Looks at the next row, and keeps it if the ECU has just heard knock. Returns whether it did.
    /// </summary>
    /// <param name="when">when the row was read, kept with the knock</param>
    /// <param name="settings">which values say the ECU heard knock</param>
    public bool Add(IReadOnlyList<LiveValue> row, string when, KnockSettings settings)
    {
        bool heard = _watcher.HeardKnock(row, settings);
        if (heard)
        {
            _events.Add(new KnockEvent(when, WithLastReadings(row)));
        }
        RememberReadings(row);
        return heard;
    }

    /// <summary>
    /// For when the next row is the first of another log, or comes after a gap: it isn't
    /// compared with the rows before. The knocks so far are kept.
    /// </summary>
    public void StartNewLog()
    {
        _watcher.Forget();
        _lastRead.Clear();
    }

    /// <summary>
    /// Forgets every knock so far, and starts again.
    /// </summary>
    public void Clear()
    {
        _events.Clear();
        StartNewLog();
    }

    // The row, with a value that has no number this time given its last reading. Without it, a
    // knock read just as engine load was missed couldn't be placed in a load table.
    private List<LiveValue> WithLastReadings(IReadOnlyList<LiveValue> row)
    {
        var filled = new List<LiveValue>();
        List<string> keys = ValueKeys.Of(row);
        for (int i = 0; i < row.Count; i++)
        {
            LiveValue value = row[i];
            if (value.Number is null && _lastRead.TryGetValue(keys[i], out LiveValue? last))
            {
                filled.Add(last);
            }
            else
            {
                filled.Add(value);
            }
        }
        return filled;
    }

    // Keeps each value's latest reading. A value no longer in the row was unticked, so its old
    // reading is forgotten: it would be long out of date by the time it's ticked again.
    private void RememberReadings(IReadOnlyList<LiveValue> row)
    {
        var inRow = new HashSet<string>();
        List<string> keys = ValueKeys.Of(row);
        for (int i = 0; i < row.Count; i++)
        {
            LiveValue value = row[i];
            string key = keys[i];
            inRow.Add(key);
            if (value.Number is not null)
            {
                _lastRead[key] = value;
            }
        }
        foreach (string key in _lastRead.Keys.ToList())
        {
            if (!inRow.Contains(key))
            {
                _lastRead.Remove(key);
            }
        }
    }
}
