namespace RomTrace.AgentRom;

/// <summary>
/// The rules for the name of a new ROM file.
/// </summary>
public static class NewFileName
{
    // The rules are Windows' on every system, as the file may be copied to a Windows laptop to be
    // flashed.
    public static void ThrowIfNotPlain(string fileName)
    {
        const string notInNames = "/\\:*?\"<>|";
        if (fileName.Any(c => char.IsControl(c) || notInNames.Contains(c)))
        {
            throw new ToolException("\"fileName\" must be only a name, like \"stage 1.bin\". The file goes in the original's folder.");
        }
        if (Path.GetExtension(fileName).ToLowerInvariant() is not (".bin" or ".hex"))
        {
            throw new ToolException("\"fileName\" must end in .bin or .hex.");
        }

        string withoutExtension = Path.GetFileNameWithoutExtension(fileName);
        bool startsOrEndsOddly = withoutExtension != withoutExtension.Trim(' ', '.');
        if (withoutExtension.Length == 0 || startsOrEndsOddly || IsDeviceName(fileName))
        {
            throw new ToolException($"\"{fileName}\" can't be used as a file's name. Pick another.");
        }
    }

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
