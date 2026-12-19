namespace RomTrace.PatchMaker;

/// <summary>
/// The patch can't be made or taken out. Nothing was changed, and the message is for the user.
/// </summary>
public sealed class PatchRefusedException(string message) : Exception(message);
