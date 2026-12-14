namespace RomTrace.RomEditor;

/// <summary>
/// The open ROM couldn't be edited or saved now, as RomTrace was busy or it isn't the ROM that was
/// meant. Nothing was done, and nothing will be later.
/// </summary>
public sealed class RomEditRefusedException(string message) : Exception(message);
