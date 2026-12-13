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
    /// also have two columns with everything the same, and so can two devices. Then only their
    /// order tells them apart, so their keys say "1 of 2" and "2 of 2". Unticking the first makes
    /// the second the only one. With the "of 2", it gets a new key then, so it isn't taken for the
    /// first and compared with its last number.
    /// </remarks>
    public static List<string> Of(IReadOnlyList<LiveValue> row)
    {
        var howMany = new Dictionary<string, int>();
        foreach (LiveValue value in row)
        {
            string key = KeyOf(value);
            howMany[key] = howMany.GetValueOrDefault(key) + 1;
        }

        var keys = new List<string>();
        var timesSeen = new Dictionary<string, int>();
        foreach (LiveValue value in row)
        {
            string key = KeyOf(value);
            int seen = timesSeen.GetValueOrDefault(key) + 1;
            timesSeen[key] = seen;
            keys.Add($"{key}|{seen} of {howMany[key]}");
        }
        return keys;
    }

    // The same for two values with everything the same.
    private static string KeyOf(LiveValue value) => value.Id + "|" + value.Name + "|" + value.Units;
}
