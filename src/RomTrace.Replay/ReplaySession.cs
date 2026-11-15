using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RomTrace.Core;
using RomTrace.Trace;

namespace RomTrace.Replay;

/// <summary>
/// Replaying and analyzing logs, without the UI: list the logs in the log folder, open some and
/// play one, or read one through to see what happened in it.
/// </summary>
/// <remarks>
/// The UI sends a <see cref="ReplayCommand"/> for each thing the user does, and gets a
/// <see cref="ReplayStateMessage"/> back through <see cref="Send"/>. While a log is open, it
/// ticks ten times a second and hands the row it's at to <see cref="RowReplayed"/>. While it's
/// playing, each tick also moves the log on and sends the state again, so the slider moves.
///
/// Commands and ticks take turns (_gate), so the fields need no other lock.
/// </remarks>
public sealed class ReplaySession : IDisposable
{
    private static readonly TimeSpan TickTime = TimeSpan.FromMilliseconds(100);

    // The most log to open at once, in bytes of CSV: about 45 minutes of a busy log. Every value
    // is kept in memory while replaying, roughly ten times what it takes in the file, and
    // RomTrace shares its memory with the live logging, which mustn't run short. (While new
    // logs are read, the ones open before stay in memory too, in case the new ones fail.)
    internal const long MaxLogBytes = 10 * 1024 * 1024;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<string> _logFolder;
    private readonly Func<string?> _definitionsPath;
    private readonly Func<KnockSettings> _knockSettings;
    private readonly ILogger _logger;

    private List<LogFolderEntry> _logFiles = [];
    private List<LoggedRun> _open = [];
    private Replayer? _replayer;            // null when no log is open
    private string _status = "Pick logs to replay.";
    private CancellationTokenSource? _stopTicking;
    private volatile bool _isOpen;          // read from other threads, through IsOpen

    // The last state sent, for a page that has just connected.
    private readonly object _sentLock = new();
    private ReplayStateMessage _lastState;

    /// <param name="logFolder">where the logs are; asked again each time, so a change in the settings counts</param>
    /// <param name="definitionsPath">logger.json, to tell which parameter each column of a log is; null if there's none</param>
    /// <param name="knockSettings">which values say the ECU heard knock, asked each time a log is analyzed; the defaults if not given</param>
    public ReplaySession(Func<string> logFolder, Func<string?> definitionsPath, ILoggerFactory? loggerFactory = null, Func<KnockSettings>? knockSettings = null)
    {
        _logFolder = logFolder;
        _definitionsPath = definitionsPath;
        _knockSettings = knockSettings ?? (() => new KnockSettings());
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<ReplaySession>();
        ListLogFiles();
        _lastState = BuildState();
    }

    /// <summary>
    /// Every message for the UI goes through here, on whichever thread made it.
    /// </summary>
    public event Action<ReplayMessage>? Send;

    /// <summary>
    /// The row the log being played is at, ten times a second while a log is open.
    /// </summary>
    public event Action<IReadOnlyList<LiveValue>>? RowReplayed;

    /// <summary>
    /// Every log just opened, with all its rows, for the heat map and the knock marks. An empty
    /// list when the replay is closed.
    /// </summary>
    public event Action<IReadOnlyList<LogRows>>? LogsChanged;

    /// <summary>
    /// Whether logs are open for replaying. Safe to ask from any thread.
    /// </summary>
    public bool IsOpen => _isOpen;

    /// <summary>
    /// Sends the last state to one UI that has just connected.
    /// </summary>
    public void SendLastState(Action<ReplayMessage> sendToNewUi)
    {
        lock (_sentLock)
        {
            sendToNewUi(_lastState);
        }
    }

    /// <summary>
    /// Does what the user asked for, then sends the new state.
    /// </summary>
    public async Task RunAsync(ReplayCommand command)
    {
        await _gate.WaitAsync();
        try
        {
            RunCommand(command);
        }
        catch (Exception ex)
        {
            // One command going wrong mustn't take RomTrace down. Tell the user, and carry on.
            // The status stays as it was: a replay that was open still is.
            _logger.LogWarning(ex, "Replay command {Type} failed", command.Type);
            string title = command.Type == "replay.analyze" ? "Couldn't analyze the log" : "Couldn't replay the log";
            Post(new ReplayErrorMessage(title, ex.Message));
        }
        finally
        {
            try
            {
                SendState();
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    private void RunCommand(ReplayCommand command)
    {
        switch (command.Type)
        {
            case "replay.refresh":
                ListLogFiles();
                break;
            case "replay.open":
                Open(command.Files ?? [], command.Amount);
                break;
            case "replay.play":
                OpenReplayer().Play();
                break;
            case "replay.pause":
                OpenReplayer().Pause();
                break;
            case "replay.speed":
                OpenReplayer().SetSpeed(Required(command.Amount));
                break;
            case "replay.seek":
                OpenReplayer().Seek(TimeSpan.FromMilliseconds(Required(command.Amount)));
                ShowCurrentRow();
                break;
            case "replay.close":
                Close();
                break;
            case "replay.analyze":
                Analyze(command.File ?? throw new InvalidOperationException("Pick a log to analyze."));
                break;
            default:
                throw new InvalidOperationException($"Unknown command: {command.Type}");
        }
    }

    /// <summary>
    /// Stops ticking. The host calls this when RomTrace stops.
    /// </summary>
    public void Dispose()
    {
        // With the gate, so a tick or command that's running finishes first, and none starts.
        // It's never released on purpose: nothing may run after this.
        _gate.Wait();
        StopTicking();
    }

    /// <summary>
    /// Lists the logs in the log folder, newest first. A folder that isn't there (nothing
    /// logged yet) or can't be read gives an empty list, rather than an error every time.
    /// </summary>
    private void ListLogFiles()
    {
        try
        {
            string folder = _logFolder();
            if (!Directory.Exists(folder))
            {
                _logFiles = [];
                return;
            }

            List<LogFolderEntry> listedBefore = _logFiles;
            _logFiles = new DirectoryInfo(folder)
                .GetFiles("*.csv")
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Select(file => DescribeLog(file, listedBefore))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Couldn't list the logs");
            _logFiles = [];
        }
    }

    // A log's entry in the list. Its length is read from the file, which is slow for a folder
    // of many logs, and the replay waits meanwhile. So a log that hasn't changed since it was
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

    private void Open(List<string> files, double? startMs)
    {
        if (files.Count == 0)
        {
            throw new InvalidOperationException("Pick at least one log to replay.");
        }
        string definitionsPath = _definitionsPath()
            ?? throw new InvalidOperationException("RomTrace needs logger.json to tell which value is which in a log. Set its folder in Settings.");
        Dictionary<string, string> ids = ParameterDatabase.LoadIdsByName(definitionsPath);

        CheckSizeOf(files);

        var runs = new List<LoggedRun>();
        foreach (string file in files)
        {
            runs.Add(ReadLog(file, ids));
        }

        StopTicking();
        _open = runs;
        _replayer = new Replayer(runs[0]);
        if (startMs is double start)
        {
            _replayer.Seek(TimeSpan.FromMilliseconds(start));
            _replayer.Play();
        }
        _isOpen = true;
        _status = $"Replaying {runs[0].File}.";
        if (runs.Count > 1)
        {
            _status += $" The heat map and knock marks have all {runs.Count} logs.";
        }
        _logger.LogInformation("Replaying {Files}", string.Join(", ", files));

        var logs = new List<LogRows>();
        foreach (LoggedRun run in runs)
        {
            logs.Add(new LogRows(run.File, run.Times, run.Rows));
        }
        Tell(LogsChanged, logs);
        ShowCurrentRow();
        StartTicking();
        ListLogFiles(); // a log may have been written meanwhile
    }

    // Nothing is kept once it's sent, so this doesn't change what's being replayed. It needs no
    // parameter IDs, because what's analyzed goes by the columns' names.
    private void Analyze(string file)
    {
        CheckSizeOf([file]);
        LoggedRun run = ReadLog(file, new Dictionary<string, string>(), keepTexts: false);
        Post(LogAnalyzer.Analyze(run, _knockSettings()));
        ListLogFiles(); // a log may have been written meanwhile
    }

    private void CheckSizeOf(List<string> files)
    {
        long totalBytes = 0;
        foreach (string file in files)
        {
            totalBytes += new FileInfo(LogPath(file)).Length;
        }
        if (totalBytes > MaxLogBytes)
        {
            throw new InvalidOperationException(
                $"That's {totalBytes / (1024 * 1024)} MB of logs, and RomTrace reads up to {MaxLogBytes / (1024 * 1024)} MB at once. Pick fewer, or shorter ones.");
        }
    }

    // Where a log is. Only a name from the list is taken, so nothing outside the log folder can be read.
    private string LogPath(string file)
    {
        if (Path.GetFileName(file) != file || !file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"\"{file}\" isn't a log in the log folder.");
        }
        return Path.Combine(_logFolder(), file);
    }

    private LoggedRun ReadLog(string file, IReadOnlyDictionary<string, string> ids, bool keepTexts = true)
    {
        // The log being written now can be replayed too, so the file is shared with the writer.
        using var stream = new FileStream(LogPath(file), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return CsvLogReader.Read(file, reader, ids, keepTexts);
    }

    private void Close()
    {
        StopTicking();
        _open = [];
        _replayer = null;
        _isOpen = false;
        _status = "Replay closed.";
        Tell(LogsChanged, []);
        ListLogFiles(); // a log may have been written meanwhile
    }

    private Replayer OpenReplayer()
    {
        return _replayer ?? throw new InvalidOperationException("Open a log to replay first.");
    }

    private static double Required(double? amount)
    {
        return amount ?? throw new InvalidOperationException("This command needs an amount.");
    }

    private void StartTicking()
    {
        _stopTicking = new CancellationTokenSource();
        _ = TickAsync(_stopTicking.Token);
    }

    private void StopTicking()
    {
        _stopTicking?.Cancel();
        _stopTicking?.Dispose();
        _stopTicking = null;
    }

    /// <summary>
    /// Ten times a second until stopped: moves the log on by the time that has really passed,
    /// and shows where it is. The row is shown while paused too: a table opened while paused
    /// needs it to show the place, and without rows coming the page soon stops showing it.
    /// </summary>
    private async Task TickAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TickTime);
        var clock = Stopwatch.StartNew();
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                await _gate.WaitAsync(stop);
                try
                {
                    TimeSpan passed = clock.Elapsed;
                    clock.Restart();
                    bool wasPlaying = _replayer?.Playing ?? false;
                    _replayer?.Advance(passed);
                    ShowCurrentRow();
                    // The state only changes while playing (the slider moves). The tick it
                    // stops at the end sends it too, so the page sees it stopped.
                    if (wasPlaying)
                    {
                        SendState();
                    }
                }
                finally
                {
                    _gate.Release();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped: the replay was closed, or another log opened.
        }
        catch (Exception ex)
        {
            // Nothing waits for this loop, so a problem would go unseen without this.
            _logger.LogError(ex, "Replaying stopped");
        }
    }

    private void ShowCurrentRow()
    {
        IReadOnlyList<LiveValue>? row = _replayer?.CurrentRow();
        if (row is not null)
        {
            Tell(RowReplayed, row);
        }
    }

    // Raises an event. Whatever listens going wrong mustn't stop the replay.
    private void Tell<T>(Action<T>? handlers, T value)
    {
        try
        {
            handlers?.Invoke(value);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't hand on the replay");
        }
    }

    private ReplayStateMessage BuildState()
    {
        return new ReplayStateMessage(
            LogFiles: _logFiles,
            Open: _open.Select(run => run.File).ToList(),
            Playing: _replayer?.Playing ?? false,
            Speed: _replayer?.Speed ?? 1,
            PositionMs: _replayer?.Position.TotalMilliseconds ?? 0,
            DurationMs: _replayer?.Run.Duration.TotalMilliseconds ?? 0,
            Status: _status);
    }

    private void SendState()
    {
        lock (_sentLock)
        {
            _lastState = BuildState();
            Post(_lastState);
        }
    }

    // A UI that fails to take a message mustn't leave a command half done.
    private void Post(ReplayMessage message)
    {
        try
        {
            Send?.Invoke(message);
        }
        catch (Exception)
        {
            // See above.
        }
    }
}
