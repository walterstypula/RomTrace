using RomTrace.PatchRecord;

namespace RomTrace.LiveTuning;

/// <summary>
/// Works out the next block to write to a table's copy in the car.
/// </summary>
internal static class BlockMaker
{
    /// <summary>
    /// One block from the first cell to send in this piece of the table to the last, or null if
    /// there are none. Any other cell in between goes as the car has it already.
    /// </summary>
    /// <param name="inRam">the table's own part of the RAM, the filling too</param>
    /// <param name="maySend">whether the cell that starts there may be sent</param>
    public static BlockToSend? Make(LiveTable table, MemoryRange inRam, int piece, int cellSize, Func<int, bool> maySend)
    {
        byte[] before = table.Cells.InCar(piece)
            ?? throw new InvalidOperationException("The car's bytes there aren't known, so nothing can be sent.");
        byte[] after = before.ToArray();
        int pieceAt = table.Cells.OffsetOf(piece);
        int? first = null;
        int last = 0; // just past the last cell to send
        for (int at = 0; at < before.Length; at += cellSize)
        {
            ReadOnlySpan<byte> inRom = table.Cells.InRom.AsSpan(pieceAt + at, cellSize);
            if (inRom.SequenceEqual(before.AsSpan(at, cellSize)) || !maySend(pieceAt + at))
            {
                continue;
            }
            inRom.CopyTo(after.AsSpan(at));
            first ??= at;
            last = at + cellSize;
        }
        if (first is null)
        {
            return null;
        }

        const int group = BlockToSend.GroupSize;
        int start = first.Value / group * group;
        int end = (last + group - 1) / group * group;
        var bytes = new byte[end - start]; // zeros, for what's past the table's end
        after.AsSpan(start, Math.Min(end, after.Length) - start).CopyTo(bytes);
        uint address = table.Cells.Address + (uint)(pieceAt + start);
        return new BlockToSend(address, bytes, inRam, new CellsToSend(table, piece, start, before, after));
    }
}
