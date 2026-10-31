namespace SsmLogger.Trace;

/// <summary>
/// Tells, row by row, when the ECU has just heard knock, from the knock values the user picked
/// in the settings.
/// </summary>
/// <remarks>
/// Knock shows in the values as a change from the row before: a correction falls (the timing
/// the ECU pulls), or a count goes up. A correction that stays pulled for a while after is the
/// same knock, not a new one, so only the change counts. It isn't safe to use from two threads
/// at once.
/// </remarks>
public sealed class KnockWatcher
{
    // Each knock value's number in the row before.
    private readonly Dictionary<string, double> _before = [];

    /// <summary>
    /// Whether this row shows a new knock, compared with the row before.
    /// </summary>
    public bool HeardKnock(IReadOnlyList<LiveValue> row, KnockSettings settings)
    {
        bool heard = false;
        var inThisRow = new HashSet<string>();
        foreach (LiveValue value in row)
        {
            bool falls = settings.FallsOnKnock(value.Name);
            bool rises = settings.RisesOnKnock(value.Name);
            if (!falls && !rises)
            {
                continue;
            }
            string key = KeyOf(value);
            inThisRow.Add(key);

            // A value in the row with no number (one missed reading) keeps its last number, so
            // a knock just after it is still seen.
            if (value.Number is null)
            {
                continue;
            }
            double now = value.Number.Value;
            if (_before.TryGetValue(key, out double before))
            {
                if ((falls && now < before) || (rises && now > before))
                {
                    heard = true;
                }
            }
            _before[key] = now;
        }

        // A knock value that's no longer in the row (unticked, say) is forgotten, so when it
        // comes back it isn't compared with a number from long before.
        foreach (string key in _before.Keys.ToList())
        {
            if (!inThisRow.Contains(key))
            {
                _before.Remove(key);
            }
        }
        return heard;
    }

    /// <summary>
    /// Forgets the rows so far, so the next row is only compared with the ones after it.
    /// </summary>
    public void Forget()
    {
        _before.Clear();
    }

    // Two values with the same name, one from the ECU and one from a device say, are kept
    // apart by their IDs; the same value logged in two units counts as two values.
    private static string KeyOf(LiveValue value)
    {
        return value.Id + "|" + value.Name + "|" + value.Units;
    }
}
