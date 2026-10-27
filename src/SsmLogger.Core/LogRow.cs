namespace SsmLogger.Core;

/// <summary>
/// One row of logged data.
/// </summary>
/// <param name="Time">When the values were read.</param>
/// <param name="Elapsed">How long after logging started.</param>
/// <param name="Values">
/// One value per parameter, in the same order as the list of parameters being logged.
/// NaN means no value: an external device with no recent reading.
/// </param>
public sealed record LogRow(DateTime Time, TimeSpan Elapsed, double[] Values);
