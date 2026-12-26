using RomTrace.Core;
using RomTrace.Trace;

namespace RomTrace.Replay;

/// <summary>
/// The folder the CSV logs are in: lists them, and reads one by its name. Nothing outside the
/// folder can be read through it.
/// </summary>
/// <remarks>
/// It remembers the last list, so use it from one thread at a time.
/// </remarks>
/// <param name="folder">where the logs are; asked again each time, so a change in the settings counts</param>
/// <param name="leaveOutLinks">true to neither list nor read a log that's a link, as the file it leads to may be outside the folder</param>
public sealed class LogFolder(Func<string> folder, bool leaveOutLinks = false)
{
    /// <summary>
    /// The most log to read at once, in bytes of CSV: about 45 minutes of a busy log. Every value
    /// is kept in memory, roughly ten times what it takes in the file, and RomTrace shares its
    /// memory with the live logging, which mustn't run short. (While new logs are read, the ones
    /// open before stay in memory too, in case the new ones fail.)
    /// </summary>
    public const long MaxLogBytes = 10 * 1024 * 1024;

    private List<LogFolderEntry> _lastList = [];

    /// <summary>
    /// The logs in the folder, newest first, or none if the folder isn't there (nothing logged
    /// yet). Throws if it can't be read.
    /// </summary>
    public IReadOnlyList<LogFolderEntry> List()
    {
        List<LogFolderEntry> listedBefore = _lastList;
        _lastList = [];

        string path = folder();
        if (!Directory.Exists(path))
        {
            return _lastList;
        }

        _lastList = new DirectoryInfo(path)
            .GetFiles("*.csv")
            .Where(file => !IsLeftOut(file))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .Select(file => DescribeLog(file, listedBefore))
            .ToList();
        return _lastList;
    }

    /// <summary>
    /// Throws, saying why, if these logs together are more than is read at once, or if one of
    /// them isn't in the folder.
    /// </summary>
    public void CheckSizeOf(IReadOnlyList<string> files)
    {
        long totalBytes = 0;
        foreach (string file in files)
        {
            totalBytes += new FileInfo(PathOf(file)).Length;
        }
        if (totalBytes > MaxLogBytes)
        {
            throw new InvalidOperationException(
                $"That's {totalBytes / (1024 * 1024)} MB of logs, and RomTrace reads up to {MaxLogBytes / (1024 * 1024)} MB at once. Pick fewer, or shorter ones.");
        }
    }

    /// <summary>
    /// Reads a whole log. It doesn't check the size: do that first, with
    /// <see cref="CheckSizeOf"/>.
    /// </summary>
    /// <param name="file">the log's name in the folder</param>
    /// <param name="known">every value that can be logged, to tell which parameter each column is; empty if that isn't needed</param>
    /// <param name="keepTexts">false to keep only the numbers, for a caller that never shows the text, to use less memory</param>
    public LogRows Read(string file, IReadOnlyList<LoggableValue> known, bool keepTexts = true)
    {
        // The log being written now can be read too, so the file is shared with the writer.
        using var stream = new FileStream(PathOf(file), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return CsvLogReader.Read(file, reader, known, keepTexts);
    }

    // Where a log is. Only a plain name is taken, so nothing outside the folder can be read.
    private string PathOf(string file)
    {
        if (Path.GetFileName(file) != file || !file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            throw NotInTheFolder(file);
        }

        string path = Path.Combine(folder(), file);
        if (IsLeftOut(new FileInfo(path)))
        {
            throw NotInTheFolder(file);
        }
        return path;
    }

    private static InvalidOperationException NotInTheFolder(string file)
    {
        return new InvalidOperationException($"\"{file}\" isn't a log in the log folder.");
    }

    private bool IsLeftOut(FileInfo file) => leaveOutLinks && file.LinkTarget is not null;

    // A log's entry in the list. Its length is read from the file, which is slow for a folder
    // of many logs, and whoever asked waits meanwhile. So a log that hasn't changed since it was
    // last listed keeps the entry it had in listedBefore.
    private static LogFolderEntry DescribeLog(FileInfo file, List<LogFolderEntry> listedBefore)
    {
        LogFolderEntry? before = listedBefore.Find(log => log.Name == file.Name);
        if (before is not null && before.Bytes == file.Length && before.LastWrittenUtc == file.LastWriteTimeUtc)
        {
            return before;
        }
        return new LogFolderEntry(file.Name, file.Length, file.LastWriteTimeUtc, LengthOf(file), file.Length > MaxLogBytes);
    }

    // Windows marks a file that's only kept in the cloud (like OneDrive's "files on demand")
    // with one of these. Reading any of such a file usually downloads all of it. The last two
    // have no name in FileAttributes.
    private const FileAttributes OnlyInTheCloud =
        FileAttributes.Offline
        | (FileAttributes)0x00040000    // FILE_ATTRIBUTE_RECALL_ON_OPEN
        | (FileAttributes)0x00400000;   // FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS

    // How long a log runs, in milliseconds. A log that can't be read here is still listed, and
    // picking it says what's wrong with it, so this just gives null. So does a log that's only
    // in the cloud, rather than download every one of them just to list them.
    private static double? LengthOf(FileInfo file)
    {
        if ((file.Attributes & OnlyInTheCloud) != 0)
        {
            return null;
        }
        try
        {
            // Shared with the writer, as the log being written now is in the list too.
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return CsvLogReader.LengthOf(stream)?.TotalMilliseconds;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
