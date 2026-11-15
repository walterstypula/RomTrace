namespace RomTrace.Replay;

/// <summary>
/// Something the user did to replay logs. <see cref="Type"/> says what; the other fields are
/// filled in only for the commands that use them.
/// </summary>
/// <remarks>
/// The commands:
/// <list type="bullet">
/// <item>replay.refresh: list the logs in the log folder again.</item>
/// <item>replay.open (Files, and Amount if wanted): open these logs, by their names in the log
/// folder. The first one is shown; with Amount, it starts playing that many milliseconds in;
/// the heat map has them all.</item>
/// <item>replay.play, replay.pause</item>
/// <item>replay.speed (Amount): how fast to play, from 0.5 (half speed) to 8.</item>
/// <item>replay.seek (Amount): jump to this many milliseconds into the log.</item>
/// <item>replay.close: stop replaying, and go back to live values.</item>
/// <item>replay.analyze (File): read this log, by its name in the log folder, and answer with a
/// <see cref="LogAnalysisMessage"/>. It doesn't change what's being replayed.</item>
/// </list>
/// </remarks>
public sealed record ReplayCommand(string Type, List<string>? Files = null, double? Amount = null, string? File = null);

/// <summary>
/// Something the replay tells the UI. <see cref="Type"/> says which kind it is.
/// </summary>
public abstract record ReplayMessage(string Type);

/// <summary>
/// Everything the replay controls show. Sent after every command, and while a log is playing,
/// ten times a second, so the slider moves.
/// </summary>
public sealed record ReplayStateMessage(
    IReadOnlyList<LogFolderEntry> LogFiles, // the logs in the log folder, newest first
    IReadOnlyList<string> Open,         // the logs opened, the one playing first; empty when not replaying
    bool Playing,
    double Speed,
    double PositionMs,                  // how far into the playing log it is
    double DurationMs,                  // how long that log runs
    string Status)                      // a line of text about what's going on
    : ReplayMessage("replayState");

/// <summary>
/// One log in the log folder, with what the page shows about it so it can be told from the rest.
/// </summary>
/// <param name="Name">its file name, which is how the page asks for it</param>
/// <param name="Bytes">how big the file is</param>
/// <param name="LastWrittenUtc">when it was last written to: for a finished log, when logging stopped</param>
/// <param name="LengthMs">how long it runs, or null if that couldn't be read</param>
/// <param name="TooBig">whether it's more than RomTrace reads at once, so it can't be opened or analyzed</param>
public sealed record LogFolderEntry(string Name, long Bytes, DateTime LastWrittenUtc, double? LengthMs, bool TooBig);

/// <summary>
/// A whole log, and the moments worth looking at in it. Every open page hears this, and only
/// the one that asked for this log shows it.
/// </summary>
public sealed record LogAnalysisMessage(
    string File,
    IReadOnlyList<double> TimesMs,          // when each row was read, from the start of the log
    IReadOnlyList<AnalysisColumn> Columns,
    IReadOnlyList<LogEvent> Events)         // earliest first
    : ReplayMessage("logAnalysis");

/// <summary>
/// One column of a log.
/// </summary>
/// <param name="Role">what it's for: "rpm", "boost", "timing", "knock", "af", "load",
/// "throttle" or "coolant", or "" for any other value</param>
/// <param name="Values">a number for each row, or null where there's none</param>
public sealed record AnalysisColumn(string Name, string Units, string Role, IReadOnlyList<double?> Values);

/// <summary>
/// A moment worth looking at in a log.
/// </summary>
/// <param name="Kind">"pull", "knock" or "boost"</param>
/// <param name="Title">what to call it, like "Pull 2"</param>
/// <param name="Detail">a line of text about it</param>
public sealed record LogEvent(string Kind, string Title, double StartMs, double EndMs, string Detail);

/// <summary>
/// Something went wrong that the user should see straight away. It has its own type, so the
/// page can tell a replay that went wrong from an error elsewhere.
/// </summary>
public sealed record ReplayErrorMessage(string Title, string Text) : ReplayMessage("replayError");
