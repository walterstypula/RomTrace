namespace RomTrace.Trace;

/// <summary>
/// Tells the values in a row apart, so each one can be followed from row to row.
/// </summary>
internal static class ValueKeys
{
    /// <summary>
    /// A key for each value in the row, in the row's order. No two are the same, and a value
    /// has the same key in every row with the same values ticked.
    /// </summary>
    /// <remarks>
    /// Two values with the same name, one from the ECU and one from a device say, are kept
    /// apart by their IDs; the same value logged in two units counts as two values. A log can
    /// also have two columns with everything the same. Then only their order tells them apart,
    /// so the second one's key says it's the second.
    /// </remarks>
    public static List<string> Of(IReadOnlyList<LiveValue> row)
    {
        var keys = new List<string>();
        var timesSeen = new Dictionary<string, int>();
        foreach (LiveValue value in row)
        {
            string key = value.Id + "|" + value.Name + "|" + value.Units;
            int seen = timesSeen.GetValueOrDefault(key) + 1;
            timesSeen[key] = seen;
            keys.Add(seen == 1 ? key : key + "|" + seen);
        }
        return keys;
    }
}
