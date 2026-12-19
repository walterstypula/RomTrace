namespace RomTrace.LiveTuning;

/// <summary>
/// A block that was sent, but that the car didn't read back as it was, or didn't answer. What the
/// car has there isn't known until it's read again.
/// </summary>
/// <param name="ReadBack">what the car read back, or null when there was no good answer</param>
internal sealed record SentAndUnknown(CellsToSend Sent, byte[]? ReadBack)
{
    /// <summary>
    /// Compares what the car turns out to have with what was sent. Returns the values it hasn't
    /// got, or null when it has something that's neither what was sent nor what it had before.
    /// </summary>
    /// <param name="inCar">the piece's bytes, read again and certain</param>
    /// <param name="pieceAt">where the piece starts in its table</param>
    public List<NotTaken>? Compare(byte[] inCar, int pieceAt, TableCells cells)
    {
        var notTaken = new List<NotTaken>();
        for (int at = 0; at < inCar.Length; at += cells.Size)
        {
            if (cells.IsSame(inCar, Sent.After, at))
            {
                continue;
            }
            if (!cells.IsSame(inCar, Sent.Before, at))
            {
                return null;
            }
            Range cell = at..(at + cells.Size);
            var value = new RefusedValue(pieceAt + at, Sent.After[cell], Sent.Before[cell]);
            notTaken.Add(new NotTaken(value, ReadBackHas(value.InCar, at)));
        }
        return notTaken;
    }

    // Whether the car's answer to the write had this value where the cell is.
    private bool ReadBackHas(byte[] value, int at)
    {
        int atInBlock = at - Sent.BlockAt;
        return ReadBack is not null && ReadBack.AsSpan(atInBlock, value.Length).SequenceEqual(value);
    }
}

/// <summary>
/// A value that was sent, but that the car hasn't got.
/// </summary>
/// <param name="CarSaidSo">its answer to the write had the old value too; otherwise that answer was lost or bad</param>
internal sealed record NotTaken(RefusedValue Value, bool CarSaidSo);
