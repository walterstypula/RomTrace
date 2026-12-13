using System.Text.Json;
using RomTrace.Mcp.Protocol;
using RomTrace.Settings;

namespace RomTrace.Mcp;

/// <summary>
/// RomTrace's settings, only ever read. They're read again each time, so a change made in
/// RomTrace counts at once.
/// </summary>
public sealed class SettingsFile(string path)
{
    /// <summary>
    /// The settings now; the normal defaults if there's no file yet. Throws if the file can't
    /// be read: the defaults would then be a guess, and could lead to another customer's folder.
    /// </summary>
    public AppSettings Read()
    {
        try
        {
            return AppSettings.Load(path);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new ToolException($"RomTrace's settings file, {path}, can't be read, so it isn't known which folders to use. {ex.Message}", ex);
        }
    }

    /// <summary>
    /// A folder from the settings, as a real path.
    /// </summary>
    /// <param name="what">what the folder is, for the message if it can't be used, like "log folder"</param>
    public static string RealFolder(string folder, string what)
    {
        string path = AppSettings.ExpandPath(folder);
        if (!Path.IsPathFullyQualified(path))
        {
            throw new ToolException($"The {what} in RomTrace's settings, \"{folder}\", isn't a full path. Pick the folder again in RomTrace's Settings.");
        }
        return path;
    }
}
