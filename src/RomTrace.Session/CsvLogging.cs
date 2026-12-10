using Microsoft.Extensions.Logging;
using RomTrace.Core;

namespace RomTrace.Session;

/// <summary>
/// The CSV log file that is open while logging is on: starting a new file, writing rows to it,
/// and closing it again.
/// </summary>
/// <remarks>
/// Threading: <see cref="Write"/> runs on the reader's thread, for every row, while
/// <see cref="Start"/> and <see cref="Stop"/> run when the user switches logging on and off.
/// Both can happen at the same moment, so everything about the open file (the writer, its path
/// and its row count) is only touched inside _lock. Then a row is never written to a file that
/// is being closed, and the row count and path always belong to the same file.
///
/// Start and Stop must not run at the same time as each other: whoever calls them makes sure of
/// that (they run one command at a time).
/// </remarks>
internal sealed class CsvLogging
{
    private readonly Lock _lock = new();
    private readonly ILogger _logger;
    private CsvLogWriter? _file;    // null unless logging to a file; use only inside _lock
    private string _path = "";      // use only inside _lock
    private int _rowCount;          // use only inside _lock

    /// <param name="logger">Where a file that couldn't be closed is noted, with the reason.</param>
    public CsvLogging(ILogger logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// For tests: how a log file is made. They swap it for one that fails.
    /// </summary>
    internal Func<string, IReadOnlyList<ILogParameter>, CsvLogWriter> CreateLogFile { get; set; } =
        (path, parameters) => new CsvLogWriter(path, parameters);

    /// <summary>
    /// Whether a log file is open now.
    /// </summary>
    public bool IsOpen
    {
        get
        {
            lock (_lock)
            {
                return _file is not null;
            }
        }
    }

    /// <summary>
    /// Starts a new CSV file in <paramref name="folder"/> (made if it isn't there), with a column
    /// for each of <paramref name="parameters"/>. Returns the new file's path, or null if a file
    /// is already open. Throws if the folder or file can't be made.
    /// </summary>
    public string? Start(string folder, IReadOnlyList<ILogParameter> parameters)
    {
        if (IsOpen)
        {
            return null;
        }

        // Making the file can be slow, so it's done outside the lock, so rows aren't held up.
        // Nothing else can open a file meanwhile, as Start and Stop never run at the same time.
        Directory.CreateDirectory(folder);
        string path = NewFilePath(folder);
        CsvLogWriter file = CreateLogFile(path, parameters);
        lock (_lock)
        {
            _file = file;
            _path = path;
            _rowCount = 0;
        }

        return path;
    }

    /// <summary>
    /// Writes a row to the open file, if there is one. If the write fails, the file is closed and
    /// this says which file and why; otherwise it returns null.
    /// </summary>
    public FailedWrite? Write(LogRow row)
    {
        lock (_lock)
        {
            if (_file is null)
            {
                return null;
            }

            try
            {
                _file.Write(row);
                _rowCount++;
                return null;
            }
            catch (IOException ex)
            {
                // The disk is full, or the USB drive was pulled out. Stop logging, but the
                // caller keeps the live values coming.
                string failedPath = _path;
                Close();
                return new FailedWrite(failedPath, ex);
            }
        }
    }

    /// <summary>
    /// Closes the open file. Returns how many rows went into which file, and whether it closed
    /// cleanly, or null if no file was open.
    /// </summary>
    public StoppedLog? Stop()
    {
        lock (_lock)
        {
            if (_file is null)
            {
                return null;
            }

            // Read before closing, while they still belong to this file.
            int rows = _rowCount;
            string path = _path;
            bool closedCleanly = Close();
            return new StoppedLog(rows, path, closedCleanly);
        }
    }

    /// <summary>
    /// The name for a new file: romtrace-(date and time).csv. Changing the ticks while logging
    /// starts a new file, which can happen twice in a second. The second one gets "-2" on the
    /// end, so it doesn't replace the first.
    /// </summary>
    private static string NewFilePath(string folder)
    {
        string stamp = $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss}";
        string path = Path.Combine(folder, $"romtrace-{stamp}.csv");
        int number = 2;
        while (File.Exists(path))
        {
            path = Path.Combine(folder, $"romtrace-{stamp}-{number}.csv");
            number++;
        }

        return path;
    }

    /// <summary>
    /// Closes the file, even if the last write to it fails. Returns false if that happened.
    /// Call it inside _lock.
    /// </summary>
    private bool Close()
    {
        try
        {
            _file?.Dispose();
            return true;
        }
        catch (IOException ex)
        {
            // The caller tells the user. This keeps the reason, for the application log.
            _logger.LogWarning(ex, "Couldn't close {Path}", _path);
            return false;
        }
        finally
        {
            _file = null;
        }
    }
}

/// <summary>
/// A row that couldn't be written to the log file at <paramref name="Path"/>, which is now closed.
/// </summary>
internal sealed record FailedWrite(string Path, IOException Error);

/// <summary>
/// A log file that was closed: how many rows went into it, and whether it closed cleanly (if
/// not, it may be missing its last rows).
/// </summary>
internal sealed record StoppedLog(int Rows, string Path, bool ClosedCleanly);
