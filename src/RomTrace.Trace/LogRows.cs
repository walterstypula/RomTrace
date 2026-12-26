namespace RomTrace.Trace;

/// <summary>
/// The rows of live values in one log, in order.
/// </summary>
/// <remarks>
/// Logs are kept apart rather than run together, so the last row of one log is never taken
/// for the row just before the first row of the next.
/// </remarks>
/// <param name="File">the log's file name</param>
/// <param name="Times">how far into the log each row was read, one for each row</param>
/// <param name="Rows">the rows</param>
public sealed record LogRows(string File, IReadOnlyList<TimeSpan> Times, IReadOnlyList<IReadOnlyList<LiveValue>> Rows)
{
    /// <summary>
    /// How long the log runs: the time of its last row.
    /// </summary>
    public TimeSpan Duration => Times.Count == 0 ? TimeSpan.Zero : Times[Times.Count - 1];
}
