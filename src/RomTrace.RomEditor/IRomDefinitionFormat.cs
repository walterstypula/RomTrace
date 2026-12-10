namespace RomTrace.RomEditor;

/// <summary>
/// One format of ECU definition files: it says which files are its own, lists the ROMs in a
/// file, and reads a ROM's definition and its bases into the records the editor uses.
/// </summary>
/// <remarks>
/// The formats are given as a list, in the order they're preferred when the same ROM is in
/// files of more than one format.
/// </remarks>
public interface IRomDefinitionFormat
{
    /// <summary>The format's name, shown to the user, like "RomTrace JSON".</summary>
    string Name { get; }

    /// <summary>
    /// True if the file is in this format. It looks only at the name and the very start of
    /// the file, as it's asked of every file in the definitions folder. A format may say true
    /// for a file with its ending whose start it can't read, so that the file is named to the
    /// user as one that couldn't be read rather than passed over without a word.
    /// </summary>
    bool IsThisFormat(string file);

    /// <summary>
    /// The ID of every ROM in the file, without their tables. It never throws for a bad file:
    /// it says what's wrong in <see cref="FileRoms.Problem"/> instead.
    /// </summary>
    FileRoms ReadRomIds(string file);

    /// <summary>
    /// Reads a ROM's definition, then the base it builds on, then that one's base, and so on.
    /// </summary>
    /// <param name="file">the file the ROM is in</param>
    /// <param name="xmlId">the ROM's ID</param>
    /// <param name="fileWithRom">
    /// For a base that isn't in a file already read, the nearest definition file of this format
    /// that has it, or null if none has. Nearest is measured from the ROM's own file: that
    /// file, then its folder and subfolders, then each folder above in turn. It's the same for
    /// every base in the chain, not measured from the base before.
    /// </param>
    /// <returns>the ROM first, then its bases</returns>
    /// <exception cref="RomDefinitionException">a file can't be read, or a base is missing</exception>
    IReadOnlyList<DefinitionRom> LoadChain(string file, string xmlId, Func<string, string?> fileWithRom);
}

/// <summary>
/// The ROMs a definition file has.
/// </summary>
/// <param name="RomIds">the ID of each ROM in it; none for a file that couldn't be read at all</param>
/// <param name="Problem">
/// What's wrong with the file, or null if nothing. A file can have IDs and a problem too: one
/// that can be read, but not used, like one written in a newer layout.
/// </param>
public sealed record FileRoms(IReadOnlyList<DefinitionRomId> RomIds, string? Problem);
