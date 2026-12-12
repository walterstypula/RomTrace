namespace RomTrace.Trace;

/// <summary>
/// Whether a logged value is the one a ROM table's axis is named after. Some definitions don't
/// say which logged value an axis is, only its name, so the name is all there is to go on.
/// </summary>
public static class NameMatch
{
    /// <summary>
    /// True when <paramref name="loggedName"/> is <paramref name="axisName"/>, ignoring capitals
    /// and spaces at the ends. An axis with no name matches nothing.
    /// </summary>
    public static bool Matches(string axisName, string loggedName)
    {
        string axis = axisName.Trim();
        if (axis.Length == 0)
        {
            return false;
        }
        return string.Equals(axis, loggedName.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
