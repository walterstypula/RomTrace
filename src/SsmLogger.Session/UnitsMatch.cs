namespace SsmLogger.Session;

/// <summary>
/// Whether a logged value's units are the units a ROM table uses for it. The two kinds of
/// definitions don't always write units the same way: a table's axis may say "Degrees F" where
/// the logger says "F", or "RPM" where the logger says "rpm".
/// </summary>
public static class UnitsMatch
{
    /// <summary>
    /// True when <paramref name="loggedUnits"/> are <paramref name="tableUnits"/> (ignoring
    /// capitals), or are one of the words in them. A table that gives no units takes any.
    /// </summary>
    public static bool Matches(string tableUnits, string loggedUnits)
    {
        string table = tableUnits.Trim();
        string logged = loggedUnits.Trim();
        if (table.Length == 0)
        {
            return true;
        }
        if (string.Equals(table, logged, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // e.g. "Degrees F" is the words "Degrees" and "F", and "(F)" is just "F".
        string[] words = table.Split([' ', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string word in words)
        {
            if (string.Equals(word, logged, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
