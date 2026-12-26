using RomTrace.AgentRom;
using RomTrace.Core;
using RomTrace.Replay;
using RomTrace.Settings;
using RomTrace.Trace;

namespace RomTrace.Mcp.Tools;

/// <summary>
/// Lists and reads the logs in the user's log folder, and says in words for the agent when one
/// can't be read.
/// </summary>
internal sealed class LogFiles
{
    private readonly LogFolder _logs;

    public LogFiles()
    {
        // A link can lead out of the log folder, so links are left out.
        _logs = new LogFolder(() => Folder, leaveOutLinks: true);
    }

    /// <summary>
    /// Where the logs are. Set at the start of every call, so that all of a call uses one folder
    /// even if the user changes it meanwhile.
    /// </summary>
    public string Folder { get; private set; } = "";

    public IReadOnlyList<LogFolderEntry> List(AppSettings settings)
    {
        Folder = SettingsFile.RealFolder(settings.LogFolder, "log folder");
        try
        {
            return _logs.List();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ToolException($"The log folder, {Folder}, can't be read. {ex.Message}", ex);
        }
    }

    /// <param name="known">every value that can be logged, to tell which parameter each column is; empty if that isn't needed</param>
    public LogRows Read(string name, AppSettings settings, IReadOnlyList<LoggableValue> known)
    {
        // Only a name the folder's own list has, so nothing else on the computer can be reached
        // through one.
        if (!List(settings).Any(log => log.Name == name))
        {
            throw new ToolException($"There's no log \"{name}\" in the log folder. list_logs gives their names.");
        }

        try
        {
            _logs.CheckSizeOf([name]);
            return _logs.Read(name, known, keepTexts: false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            throw new ToolException($"{name} can't be read. {ex.Message}", ex);
        }
    }
}
