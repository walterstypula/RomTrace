using SsmLogger.Trace;

namespace SsmLogger.Replay;

/// <summary>
/// One log file, read for replaying.
/// </summary>
/// <param name="File">its file name, e.g. "ssmlog-20261029-101500.csv"</param>
/// <param name="Times">when each row was read, from the start of the log</param>
/// <param name="Rows">each row's values, in the log's order</param>
public sealed record LoggedRun(string File, IReadOnlyList<TimeSpan> Times, IReadOnlyList<IReadOnlyList<LiveValue>> Rows)
{
    /// <summary>
    /// How long the log runs: the time of its last row.
    /// </summary>
    public TimeSpan Duration
    {
        get
        {
            if (Times.Count == 0)
            {
                return TimeSpan.Zero;
            }
            return Times[Times.Count - 1];
        }
    }
}
