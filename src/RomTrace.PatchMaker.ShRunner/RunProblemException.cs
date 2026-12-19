namespace RomTrace.PatchMaker.ShRunner;

/// <summary>
/// The program did something the real processor wouldn't, or that isn't known here, so the run is
/// over. The message says what and where, as a sentence.
/// </summary>
internal sealed class RunProblemException(string message) : Exception(message);
