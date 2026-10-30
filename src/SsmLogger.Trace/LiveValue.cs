namespace SsmLogger.Trace;

/// <summary>
/// One value in a row of live values, as the logger shows it.
/// </summary>
/// <param name="Id">the ECU parameter's ID, e.g. "P8" for engine speed; "" for a value from a device</param>
/// <param name="Name">e.g. "Engine Speed"</param>
/// <param name="Units">e.g. "rpm"</param>
/// <param name="Text">the value as shown, e.g. "2450"; "" for no value</param>
/// <param name="Number">the value as a number, or null for no value</param>
public sealed record LiveValue(string Id, string Name, string Units, string Text, double? Number);
