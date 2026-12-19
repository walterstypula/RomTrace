using RomTrace.Core;
using RomTrace.PatchRecord;

namespace RomTrace.LiveTuning;

/// <summary>
/// One block of bytes to write to the car's RAM.
/// </summary>
/// <param name="Address">where the first goes, in full</param>
/// <param name="AllowedIn">the only part of the RAM this block may touch</param>
/// <param name="Cells">what it changes of a table, or null when it isn't about a table</param>
internal sealed record BlockToSend(uint Address, byte[] Bytes, MemoryRange AllowedIn, CellsToSend? Cells = null)
{
    /// <summary>
    /// The most bytes written at once. More would hold up the live values for longer.
    /// </summary>
    public const int MostBytes = 32;

    /// <summary>
    /// The ECU writes 4 bytes at a time, pausing between. A block of whole groups never has a
    /// value split across a pause.
    /// </summary>
    public const int GroupSize = 4;

    /// <summary>
    /// Writes it. Returns what the car read back, which may not be what was sent.
    /// </summary>
    /// <exception cref="InvalidOperationException">it isn't a block that may be sent, so nothing was</exception>
    public byte[] Send(IEcuConnection ecu)
    {
        // The ECU would take a write anywhere in its RAM, so this is checked here, last thing,
        // whatever was worked out before.
        bool isInside = Address >= AllowedIn.Start && (long)Address + Bytes.Length <= AllowedIn.End;
        bool isWholeGroups = Address % GroupSize == 0 && Bytes.Length % GroupSize == 0;
        if (!isInside || !isWholeGroups || Bytes.Length == 0 || Bytes.Length > MostBytes)
        {
            throw new InvalidOperationException($"RomTrace was about to write {Bytes.Length} bytes to {Address:X8}, where it mustn't. Nothing was sent.");
        }
        return ecu.WriteBlock(EcuMemory.AddressToSend(Address), Bytes);
    }
}

/// <summary>
/// The part of a table a block changes. Before and After have the whole piece's bytes.
/// </summary>
/// <param name="Piece">which piece of the table it's in</param>
/// <param name="BlockAt">where the block starts in the piece</param>
/// <param name="Before">what the car has there now</param>
/// <param name="After">what it has once the block is written</param>
internal sealed record CellsToSend(LiveTable Table, int Piece, int BlockAt, byte[] Before, byte[] After);
