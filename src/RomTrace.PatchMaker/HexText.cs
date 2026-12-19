using System.Globalization;

namespace RomTrace.PatchMaker;

/// <summary>
/// Reads addresses and lengths written as hex.
/// </summary>
internal static class HexText
{
    /// <summary>
    /// The number, from hex with nothing before or after it, like "FFFF8000". Null if it isn't one.
    /// </summary>
    public static uint? Read(string? text)
    {
        if (uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint number))
        {
            return number;
        }
        return null;
    }

    /// <summary>
    /// An address as it's shown to the user, like "FFFF8000" or "1100".
    /// </summary>
    public static string Show(long address) => address.ToString("X", CultureInfo.InvariantCulture);
}
