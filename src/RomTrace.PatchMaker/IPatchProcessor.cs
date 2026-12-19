namespace RomTrace.PatchMaker;

/// <summary>
/// All that depends on the ECU's processor: the machine code a patch needs, and how the ECU's
/// program describes a table. One for each processor.
/// </summary>
public interface IPatchProcessor
{
    /// <summary>
    /// Its name in the data files, like "SH-2E".
    /// </summary>
    string Name { get; }

    /// <summary>
    /// The first address its RAM can be at. Writing outside its RAM could change the registers
    /// the processor runs the engine with.
    /// </summary>
    uint RamStart { get; }

    /// <summary>
    /// The first address past where its RAM can be.
    /// </summary>
    uint RamEnd { get; }

    /// <summary>
    /// How many bytes the start-up routine takes, wherever it is.
    /// </summary>
    int StartUpRoutineLength { get; }

    /// <summary>
    /// The routine the ECU calls at start-up in place of its own: it calls that one, copies the
    /// tables to RAM, then the marker.
    /// </summary>
    /// <param name="address">where the routine will be, on a multiple of 4</param>
    byte[] MakeStartUpRoutine(uint address, StartUpPlaces places);

    /// <summary>
    /// Why the start of the block write function can't be replaced by a jump, to follow "the
    /// block write function", or null if it can.
    /// </summary>
    /// <param name="start">where the function is, and the bytes to replace</param>
    string? WhyNotReplaceable(ExpectedBytes start);

    /// <summary>
    /// The jump that replaces the start of the block write function. It has as many bytes.
    /// </summary>
    byte[] MakeJump(uint address, uint target);

    /// <summary>
    /// The routine the jump goes to: it does what the block write function does, with nothing
    /// able to interrupt it, so the engine never sees half a value.
    /// </summary>
    /// <param name="address">where the routine will be, on a multiple of 4</param>
    /// <param name="replaced">where the function starts, and the bytes the jump replaced</param>
    byte[] MakeBlockWriteRoutine(uint address, ExpectedBytes replaced);

    /// <summary>
    /// How many bytes a table's description has. Not for a pointer that goes straight to the cells.
    /// </summary>
    int DescriptionLength(TablePointerKind kind);

    /// <summary>
    /// Why a description isn't this table's, to follow "the description", or null if it is.
    /// </summary>
    string? WhyNotItsDescription(byte[] description, TablePointerKind kind, PatchableTable table);

    /// <summary>
    /// A copy of a description, with the cells somewhere else.
    /// </summary>
    byte[] MoveCells(byte[] description, TablePointerKind kind, uint newCells);
}

/// <summary>
/// What the start-up routine has to know, all of it addresses.
/// </summary>
/// <param name="OldFunction">the ECU's own function, to be called first</param>
/// <param name="TableCount">the number of tables to copy, 2 bytes. It mustn't be 0</param>
/// <param name="Tables">the list of tables to copy, 16 bytes each: from, to, how many bytes (not 0), and 4 more</param>
/// <param name="MarkerInRom">the marker's 16 bytes, on a multiple of 4</param>
/// <param name="MarkerInRam">where the marker goes, on a multiple of 4</param>
public sealed record StartUpPlaces(uint OldFunction, uint TableCount, uint Tables, uint MarkerInRom, uint MarkerInRam);
