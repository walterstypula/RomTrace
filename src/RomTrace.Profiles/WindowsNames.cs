namespace RomTrace.Profiles;

/// <summary>
/// The names Windows keeps for devices, so no file there can have them.
/// </summary>
public static class WindowsNames
{
    /// <summary>
    /// Whether Windows takes this name for a device rather than a file: CON, or COM1, which can
    /// be a cable. It does whatever comes after a dot, so CON.bin is one too.
    /// </summary>
    public static bool IsDeviceName(string name)
    {
        string start = name.Split('.', ':')[0].TrimEnd(' ').ToUpperInvariant();
        if (start is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$")
        {
            return true;
        }
        // Windows counts the small raised 1, 2 and 3 as digits here.
        return start.Length == 4 && (start.StartsWith("COM") || start.StartsWith("LPT")) && "0123456789\u00B9\u00B2\u00B3".Contains(start[3]);
    }
}
