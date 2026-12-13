namespace RomTrace.Mcp;

/// <summary>
/// What the user started the program with. They're in the agent app's own settings, where the
/// agent can't change them from here.
/// </summary>
/// <param name="RomFolders">the only folders ROMs may be opened from, as full paths; empty for none</param>
/// <param name="AllowSave">whether a changed ROM may be saved</param>
/// <param name="SettingsPath">another settings file to use, or null for RomTrace's own</param>
public sealed record StartOptions(IReadOnlyList<string> RomFolders, bool AllowSave, string? SettingsPath)
{
    public const string Usage = """
        RomTrace.Mcp lets an AI agent read RomTrace's logs and ROMs. The agent's app starts it.

        Options:
          --rom-folder <full path>  Let the agent open the ROMs in this folder and its subfolders.
                                    Give it once for each folder. Without it, no ROM can be opened.
          --allow-save              Let the agent save a changed ROM, as a new file.
          --settings <full path>    Use this settings file instead of RomTrace's own.
        """;

    /// <summary>
    /// Reads the options. Throws an <see cref="ArgumentException"/>, saying why, if one is
    /// wrong: starting without it could leave the user thinking a folder is allowed, or isn't.
    /// </summary>
    public static StartOptions Read(string[] args)
    {
        var romFolders = new List<string>();
        bool allowSave = false;
        string? settingsPath = null;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--rom-folder":
                    i++;
                    romFolders.Add(FullPath("--rom-folder", args, i));
                    break;

                case "--allow-save":
                    allowSave = true;
                    break;

                case "--settings":
                    i++;
                    settingsPath = FullPath("--settings", args, i);
                    break;

                default:
                    throw new ArgumentException($"There's no option \"{args[i]}\".");
            }
        }
        return new StartOptions(romFolders, allowSave, settingsPath);
    }

    private static string FullPath(string option, string[] args, int index)
    {
        if (index >= args.Length)
        {
            throw new ArgumentException($"{option} needs a full path after it.");
        }

        // Anything less than a full path would depend on the folder the agent's app happens to
        // run this in, so it could allow a folder the user never meant.
        string path = args[index];
        if (!Path.IsPathFullyQualified(path) || AllowedFolders.IsDevicePath(path))
        {
            throw new ArgumentException($"{option} needs a full path, starting at the drive or at /, and \"{path}\" isn't one.");
        }
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }
}
