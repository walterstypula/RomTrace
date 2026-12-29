using RomTrace.PatchRecord;

namespace RomTrace.PatchMaker;

/// <summary>
/// What has to be known about one ROM to put the live tuning patch in it, as its data file says.
/// </summary>
/// <param name="InternalId">the ID text in the ROM the file is for</param>
/// <param name="RomId">the 5-byte ROM ID the ECU gives on connecting, as hex</param>
/// <param name="Processor">the ECU's processor, like "SH-2E"</param>
/// <param name="StartUpPointer">the pointer to the function the ECU calls at start-up, after it has cleared its RAM</param>
/// <param name="BlockWrite">the start of the function that answers the ECU's block write command</param>
/// <param name="FreeRam">RAM the ECU doesn't use</param>
/// <param name="FreeRom">ROM with nothing in it: every byte is FF</param>
/// <param name="Tables">the tables that can be read from RAM</param>
/// <param name="ToCheck">what still has to be checked by hand, in words for the user; empty if nothing is</param>
public sealed record PatchData(
    string InternalId,
    string RomId,
    string Processor,
    ExpectedPointer StartUpPointer,
    ExpectedBytes BlockWrite,
    MemoryRange FreeRam,
    MemoryRange FreeRom,
    IReadOnlyList<PatchableTable> Tables,
    IReadOnlyList<string> ToCheck);

/// <summary>
/// A 4-byte pointer in the ROM, and what it must hold before anything is changed.
/// </summary>
public sealed record ExpectedPointer(uint Address, uint Holds);

/// <summary>
/// Bytes in the ROM, and what they must be before anything is changed.
/// </summary>
public sealed record ExpectedBytes(uint Address, byte[] Holds)
{
    /// <summary>
    /// Just past the last byte.
    /// </summary>
    public long End => (long)Address + Holds.Length;
}

/// <summary>
/// A table that can be read from RAM.
/// </summary>
/// <param name="Name">its name, the same as in the ROM's definition</param>
/// <param name="Group">the heading it's listed under</param>
/// <param name="Picked">true to suggest it when a patch is made</param>
/// <param name="GoesWith">tables that must be picked with it, as the ECU uses them together</param>
/// <param name="Cells">where its cells are in the ROM</param>
/// <param name="Across">how many cells one row has</param>
/// <param name="Down">how many rows it has</param>
/// <param name="ValueSize">how many bytes one cell takes: 1, 2 or 4</param>
/// <param name="Pointers">every pointer the ECU reads the cells through</param>
public sealed record PatchableTable(
    string Name,
    string Group,
    bool Picked,
    IReadOnlyList<string> GoesWith,
    uint Cells,
    int Across,
    int Down,
    byte ValueSize,
    IReadOnlyList<TablePointer> Pointers)
{
    /// <summary>
    /// How many bytes its cells take.
    /// </summary>
    public uint Length => (uint)(Across * Down * ValueSize);
}

/// <summary>
/// A pointer the ECU reads a table through, and what it must hold before anything is changed.
/// </summary>
public sealed record TablePointer(uint Address, uint Holds, TablePointerKind Kind);

/// <summary>
/// What a table's pointer points to.
/// </summary>
public enum TablePointerKind
{
    /// <summary>The description of a table with one axis.</summary>
    OneAxis,

    /// <summary>The description of a table with two axes.</summary>
    TwoAxis,

    /// <summary>The cells themselves, with no description.</summary>
    Value,
}
