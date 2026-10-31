namespace SsmLogger.Trace;

/// <summary>
/// The rows of live values in one log, in order.
/// </summary>
/// <remarks>
/// Logs are kept apart rather than run together, so the last row of one log is never taken
/// for the row just before the first row of the next.
/// </remarks>
public sealed record LogRows(IReadOnlyList<IReadOnlyList<LiveValue>> Rows);
