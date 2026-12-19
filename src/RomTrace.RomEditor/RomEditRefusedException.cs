namespace RomTrace.RomEditor;

/// <summary>
/// The open ROM couldn't be edited or saved now: RomTrace was busy, it isn't the ROM that was meant,
/// or the change isn't allowed. Nothing was done, and nothing will be later. The message is for the
/// user.
/// </summary>
public sealed class RomEditRefusedException(string message) : Exception(message);
