using Microsoft.Extensions.Logging;
using RomTrace.Core;

namespace RomTrace.RomEditor;

/// <summary>
/// The values logger.json says can be logged, whatever the ECU. The file can be big, so it's
/// read again only when it has changed.
/// </summary>
/// <remarks>
/// It isn't safe to use from two threads at once.
/// </remarks>
/// <param name="findFile">the full path of logger.json, or null when there is none; asked every time, as the user can change its folder</param>
internal sealed class KnownLoggedValues(Func<string?> findFile, ILogger logger)
{
    private FileVersion? _versionRead;               // the file the values below are from; null before one is read
    private IReadOnlyList<LoggableValue>? _values;   // null when what's in that file can't be used
    private FileVersion? _versionWarnedAbout;        // so a problem is written to the log once, not for every table shown

    /// <summary>
    /// Every value that can be logged, or null when there's no logger.json, or it can't be
    /// read. Never throws: a table can be shown without them.
    /// </summary>
    public IReadOnlyList<LoggableValue>? Read()
    {
        FileVersion? version = LookAtFile();
        if (version is null)
        {
            return null;
        }
        if (version == _versionRead)
        {
            return _values;
        }

        try
        {
            _values = ParameterDatabase.LoadLoggableValues(version.Path);
            _versionRead = version;
            return _values;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It may only be locked for a moment, so it's tried again the next time.
            WarnOnce(version, ex);
            return null;
        }
        catch (Exception ex)
        {
            // What's in it is wrong, so it isn't tried again until it changes.
            _values = null;
            _versionRead = version;
            WarnOnce(version, ex);
            return null;
        }
    }

    // Which file it is now, and when it was last changed. Null when there isn't one.
    private FileVersion? LookAtFile()
    {
        try
        {
            string? path = findFile();
            if (path is null)
            {
                return null;
            }
            var file = new FileInfo(path);
            return file.Exists ? new FileVersion(file.FullName, file.Length, file.LastWriteTimeUtc) : null;
        }
        catch (Exception ex)
        {
            // Only the kind of error: its text may have the full path, which holds the user's name.
            logger.LogWarning("Couldn't look for logger.json ({Problem})", ex.GetType().Name);
            return null;
        }
    }

    private void WarnOnce(FileVersion version, Exception ex)
    {
        if (version == _versionWarnedAbout)
        {
            return;
        }
        _versionWarnedAbout = version;
        // Only the file's name goes in the log: its full path holds the user's name.
        string fileName = Path.GetFileName(version.Path);
        string problem = ex.Message.Replace(version.Path, fileName);
        logger.LogWarning("Couldn't read {File}, so a table can't say when no logged value matches its axis: {Problem}", fileName, problem);
    }

    /// <summary>
    /// A file as it was at one time. When any of these differs, it's read again.
    /// </summary>
    private sealed record FileVersion(string Path, long Length, DateTime LastWriteUtc);
}
