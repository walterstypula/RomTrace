namespace RomTrace.Definitions.EcuFlash;

/// <summary>
/// Text from a definition file, made fit to put in a message.
/// </summary>
internal static class MessageText
{
    // The most characters of a value shown in a message. A file can hold a value of any length,
    // and a message with pages of it in would hide what it's saying.
    private const int LongestValue = 40;

    /// <summary>
    /// The text, or its first 40 characters followed by "..." if it's longer.
    /// </summary>
    public static string Shorten(string text)
    {
        if (text.Length <= LongestValue)
        {
            return text;
        }
        return text[..LongestValue] + "...";
    }
}
