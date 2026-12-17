using RomTrace.Profiles;
using RomTrace.RomEditor;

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
        if (!RomFiles.IsRomName(fileName))
        {
            throw new ToolException("\"fileName\" must end in .bin or .hex.");
        }

        string withoutExtension = Path.GetFileNameWithoutExtension(fileName);
        bool startsOrEndsOddly = withoutExtension != withoutExtension.Trim(' ', '.');
        if (withoutExtension.Length == 0 || startsOrEndsOddly || WindowsNames.IsDeviceName(fileName))
        {
            throw new ToolException($"\"{fileName}\" can't be used as a file's name. Pick another.");
        }
    }
}
