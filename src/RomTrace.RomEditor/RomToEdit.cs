namespace RomTrace.RomEditor;

/// <summary>
/// The open ROM, as other code gets it to work on. Only for use inside that work: before and after
/// it, the user's commands may be changing the ROM.
/// </summary>
/// <param name="Rom">the open ROM itself, not a copy</param>
/// <param name="Path">the full path it was opened from, or last saved as</param>
/// <param name="LastWrittenUtc">when that file had last been written, as it was opened or saved; the default if that couldn't be read after a save</param>
/// <param name="FileSize">how big the file is, in bytes</param>
/// <param name="Checksums">what its checksums were like when it was opened, whatever was saved since</param>
/// <param name="Found">the definition it was opened with</param>
/// <param name="TablesLeftOut">the definition's tables that couldn't be used, each as "Name: why"</param>
public sealed record RomToEdit(RomImage Rom, string Path, DateTime LastWrittenUtc, int FileSize, ChecksumReport Checksums,
    FoundDefinition Found, IReadOnlyList<string> TablesLeftOut);

/// <summary>
/// What other code did to the open ROM.
/// </summary>
/// <param name="Answer">what it gives back to whoever asked for it</param>
/// <param name="ChangedTable">the table it changed, to bring to the front; null when it changed none</param>
/// <param name="Status">what the status says about the change; null to leave the status as it is</param>
public sealed record RomEdit<T>(T Answer, string? ChangedTable = null, string? Status = null);

/// <summary>
/// How other code wants the open ROM saved.
/// </summary>
/// <param name="Path">the new file's full path</param>
/// <param name="Status">
/// what the status says was done, like "Ann saved the ROM as tuned.bin"; null for "Saved" and the
/// file's name. It has no full stop, as what was done about the checksums always follows it.
/// </param>
public sealed record RomSave(string Path, string? Status = null);

/// <summary>
/// A ROM just saved as a new file.
/// </summary>
/// <param name="Path">the new file's full path</param>
/// <param name="Checksums">what its checksums are like, with what was done about them</param>
public sealed record SavedRom(string Path, ChecksumReport Checksums);
