namespace RomTrace.Core;

/// <summary>
/// A value logger.json says can be logged from some ECU, in one set of units. A value that can
/// be shown in two units is two of these, with the same ID.
/// </summary>
/// <param name="Id">e.g. "P8" for engine speed</param>
/// <param name="Name">e.g. "Engine Speed"</param>
/// <param name="Units">e.g. "rpm"; "" when the file gives none</param>
public sealed record LoggableValue(string Id, string Name, string Units);
