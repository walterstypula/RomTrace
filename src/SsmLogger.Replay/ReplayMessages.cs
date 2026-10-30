namespace SsmLogger.Replay;

/// <summary>
/// Something the user did to replay logs. <see cref="Type"/> says what; the other fields are
/// filled in only for the commands that use them.
/// </summary>
/// <remarks>
/// The commands:
/// <list type="bullet">
/// <item>replay.refresh: list the logs in the log folder again.</item>
/// <item>replay.open (Files): open these logs, by their names in the log folder. The first one
/// plays; the heat map has them all.</item>
/// <item>replay.play, replay.pause</item>
/// <item>replay.speed (Amount): how fast to play, from 0.5 (half speed) to 8.</item>
/// <item>replay.seek (Amount): jump to this many milliseconds into the log.</item>
/// <item>replay.close: stop replaying, and go back to live values.</item>
/// </list>
/// </remarks>
public sealed record ReplayCommand(string Type, List<string>? Files = null, double? Amount = null);

/// <summary>
/// Something the replay tells the UI. <see cref="Type"/> says which kind it is.
/// </summary>
public abstract record ReplayMessage(string Type);

/// <summary>
/// Everything the replay controls show. Sent after every command, and while a log is playing,
/// ten times a second, so the slider moves.
/// </summary>
public sealed record ReplayStateMessage(
    IReadOnlyList<string> LogFiles,     // the logs in the log folder, newest first
    IReadOnlyList<string> Open,         // the logs opened, the one playing first; empty when not replaying
    bool Playing,
    double Speed,
    double PositionMs,                  // how far into the playing log it is
    double DurationMs,                  // how long that log runs
    string Status)                      // a line of text about what's going on
    : ReplayMessage("replayState");

/// <summary>
/// Something went wrong that the user should see straight away.
/// </summary>
public sealed record ReplayErrorMessage(string Title, string Text) : ReplayMessage("error");
