namespace SsmLogger.Trace;

/// <summary>
/// Tells, row by row, when the ECU has just heard knock, from the knock values being logged.
/// </summary>
/// <remarks>
/// Knock shows in the values as a change from the row before: the feedback knock correction
/// pulls timing (it falls), or a knock count or knock signal goes up. A correction that stays
/// pulled for a while after is the same knock, not a new one, so only the change counts.
/// Learned corrections ("Fine Learning Knock Correction") change slowly over many drives, so
/// they're left out. It isn't safe to use from two threads at once.
/// </remarks>
public sealed class KnockWatcher
{
    // Each knock value's number in the row before, by its name and units.
    private readonly Dictionary<string, double> _before = [];

    /// <summary>
    /// Whether this row shows a new knock, compared with the row before.
    /// </summary>
    public bool HeardKnock(IReadOnlyList<LiveValue> row)
    {
        // A knock value that's no longer in the row (unticked, say) is forgotten, so when it
        // comes back it isn't compared with a number from long before.
        foreach (string key in _before.Keys.ToList())
        {
            if (!row.Any(value => KeyOf(value) == key))
            {
                _before.Remove(key);
            }
        }

        bool heard = false;
        foreach (LiveValue value in row)
        {
            // A value in the row with no number (one missed reading) keeps its last number, so
            // a knock just after it is still seen.
            KnockKind kind = KindOf(value.Name);
            if (kind == KnockKind.NotKnock || value.Number is null)
            {
                continue;
            }

            string key = KeyOf(value);
            double now = value.Number.Value;
            if (_before.TryGetValue(key, out double before))
            {
                if (kind == KnockKind.FallsOnKnock && now < before)
                {
                    heard = true;
                }
                if (kind == KnockKind.RisesOnKnock && now > before)
                {
                    heard = true;
                }
            }
            _before[key] = now;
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

    private enum KnockKind { NotKnock, FallsOnKnock, RisesOnKnock }

    // The same value logged in two units counts as two values.
    private static string KeyOf(LiveValue value)
    {
        return value.Name + "|" + value.Units;
    }

    // Which way a value moves when the ECU hears knock, from the usual words in its name.
    private static KnockKind KindOf(string name)
    {
        string lowerName = name.ToLowerInvariant();
        if (!lowerName.Contains("knock") || lowerName.Contains("learn"))
        {
            return KnockKind.NotKnock;
        }
        if (lowerName.Contains("correction"))
        {
            return KnockKind.FallsOnKnock;
        }
        if (lowerName.Contains("count") || lowerName.Contains("sum") || lowerName.Contains("signal"))
        {
            return KnockKind.RisesOnKnock;
        }
        return KnockKind.NotKnock;
    }
}
