namespace SsmLogger.Trace;

/// <summary>
/// One time the ECU heard knock, and every value at that moment.
/// </summary>
/// <param name="When">when it happened, e.g. "14:32:05", or "drive.csv at 1:42" in a log being replayed</param>
/// <param name="Values">the row of values at that moment, so any table can find where the car was in it</param>
public sealed record KnockEvent(string When, IReadOnlyList<LiveValue> Values);
