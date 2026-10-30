namespace SsmLogger.RomEditor;

/// <summary>
/// Checks that a ROM file is the size its definition says.
/// </summary>
internal static class RomFileSize
{
    /// <summary>
    /// A sentence to add to the status if the file isn't the size its definition says (like
    /// "512kb"), or "" if it is.
    /// </summary>
    internal static string SizeWarning(int length, string? fileSize)
    {
        string text = (fileSize ?? "").Trim().ToLowerInvariant();
        string digits = new(text.TakeWhile(char.IsDigit).ToArray());
        if (!long.TryParse(digits, out long number))
        {
            return "";
        }

        long expected;
        switch (text[digits.Length..].Trim())
        {
            case "kb":
                expected = number * 1024;
                break;
            case "mb":
                expected = number * 1024 * 1024;
                break;
            default:
                return ""; // a size SsmLogger can't read, so nothing to compare with
        }

        if (expected == length)
        {
            return "";
        }
        return $" This file is {SizeText(length)}, but the definition says {fileSize}, so it may not be the ROM the definition is for.";
    }

    // e.g. "512 KB", or "900 bytes" for a file too small to be a whole KB.
    private static string SizeText(int length) =>
        length % 1024 == 0 ? $"{length / 1024} KB" : $"{length} bytes";
}
