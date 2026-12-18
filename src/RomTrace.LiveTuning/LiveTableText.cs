namespace RomTrace.LiveTuning;

/// <summary>
/// The sentences that say how a table compares with the car's copy.
/// </summary>
internal static class LiveTableText
{
    /// <param name="hasPatch">false when the car hasn't got this ROM's patch, so nothing is read</param>
    /// <param name="waitsForLogFile">true when it isn't read until the log file being written is closed</param>
    public static string For(LiveTable table, bool hasPatch, bool waitsForLogFile)
    {
        switch (table.State)
        {
            case LiveTableStates.InStep:
                return "The same in the car and in this ROM.";
            case LiveTableStates.Differs:
                return Differs(table.CountDifferingCells(), table.CellCount);
        }

        if (!hasPatch)
        {
            return "Not read, as the car hasn't got this ROM's patch.";
        }
        if (table.GaveUp)
        {
            return "Couldn't be read: the car gave no good answer, twice in a row. Read it again to try once more.";
        }
        if (waitsForLogFile)
        {
            return "Waiting: while a log file is being written, only the table on screen is read.";
        }
        if (table.BytesRead == table.Length)
        {
            return "Reading part of it once more, to be sure it differs.";
        }
        if (table.BytesRead > 0)
        {
            return $"Being read from the car: {table.BytesRead} of {table.Length} bytes so far.";
        }
        return "Not read from the car yet.";
    }

    private static string Differs(int cells, int cellCount)
    {
        string howMany = cells == 1 ? $"1 of {cellCount} cells differs" : $"{cells} of {cellCount} cells differ";
        return $"{howMany} between the car and this ROM. Start from the car to copy its values into this table. " +
            "Switching the car off puts its tables back to what was flashed.";
    }
}
