namespace RomTrace.PatchMaker;

// The data file just as it's written, with its addresses and bytes still hex text. Every
// property without "?" has to be in the file.

/// <summary>
/// Only the version, which is read first: the rest of a newer file may look different.
/// </summary>
internal sealed record PatchDataVersion(int? FormatVersion);

internal sealed record PatchDataFile(
    int FormatVersion,
    string InternalId,
    string RomId,
    string Processor,
    PointerInFile StartUpPointer,
    PointerInFile BlockWrite,
    RangeInFile FreeRam,
    RangeInFile FreeRom,
    List<TableInFile> Tables,
    List<string>? ToCheck = null);

internal sealed record PointerInFile(string Address, string Holds);

internal sealed record RangeInFile(string Start, string Length);

internal sealed record TableInFile(
    string Name,
    string Group,
    string Cells,
    int Across,
    int Down,
    int ValueSize,
    List<TablePointerInFile> Pointers,
    bool Picked = false,
    List<string>? GoesWith = null);

internal sealed record TablePointerInFile(string Address, string Holds, string Kind);
