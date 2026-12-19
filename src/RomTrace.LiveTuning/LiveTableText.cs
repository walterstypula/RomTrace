namespace RomTrace.LiveTuning;

/// <summary>
/// The sentences that say how a table compares with the car's copy, and what's happening to its
/// changes.
/// </summary>
internal static class LiveTableText
{
    /// <param name="writingIsOn">whether changes go to the car</param>
    /// <param name="hasPatch">false when the car hasn't got this ROM's patch, so nothing is read</param>
    /// <param name="waitsForLogFile">true when it isn't read until the log file being written is closed</param>
    public static string For(LiveTable table, bool writingIsOn, bool hasPatch, bool waitsForLogFile)
    {
        var sentences = new List<string>();
        if (table.RefusedCells > 0)
        {
            sentences.Add(Refused(table.RefusedCells));
        }
        if (table.WaitingCells > 0)
        {
            AddWaiting(sentences, table);
        }
        if (table.RefusedForGoodCells > 0)
        {
            sentences.Add(RefusedForGood(table.RefusedForGoodCells));
        }
        if (sentences.Count == 0 || table.State == LiveTableStates.Differs || !table.IsJoined)
        {
            sentences.Add(Compared(table, writingIsOn, hasPatch, waitsForLogFile));
        }
        if (writingIsOn && table.Axes.Problem != "")
        {
            sentences.Add($"Changes to it aren't sent to the car, as {table.Axes.Problem}.");
        }
        return string.Join(" ", sentences);
    }

    private static string Refused(int cells)
    {
        string those = cells == 1 ? "1 changed cell, so it's" : $"{cells} changed cells, so they're";
        return $"The car didn't take {those} being put back in this ROM. If an Open or Save As window is showing, that's done once it's closed.";
    }

    private static string RefusedForGood(int cells) => cells == 1
        ? "The car doesn't take the value of 1 changed cell, so it's only in this ROM. It isn't sent again until you change it."
        : $"The car doesn't take the values of {cells} changed cells, so they're only in this ROM. They aren't sent again until you change them.";

    private static void AddWaiting(List<string> sentences, LiveTable table)
    {
        int pastLimits = table.WaitingPastLimits;
        int toSend = table.CellsStillToSend;
        if (table.IsCheckingAWrite)
        {
            sentences.Add("Waiting for the car: what was sent is being read again, to see whether the car took it.");
        }
        else if (toSend > 0)
        {
            string cells = toSend == 1 ? "1 changed cell is" : $"{toSend} changed cells are";
            sentences.Add($"Waiting for the car: {cells} still to be sent.");
        }
        if (pastLimits > 0)
        {
            sentences.Add(pastLimits == 1
                ? "1 cell wasn't sent to the car, as its value is past the table's limits."
                : $"{pastLimits} cells weren't sent to the car, as their values are past the table's limits.");
        }
    }

    private static string Compared(LiveTable table, bool writingIsOn, bool hasPatch, bool waitsForLogFile)
    {
        switch (table.State)
        {
            case LiveTableStates.InStep:
                return "The same in the car and in this ROM.";
            case LiveTableStates.Differs:
                return Differs(table, writingIsOn);
        }

        if (!hasPatch)
        {
            return "Not read, as the car hasn't got this ROM's patch.";
        }
        if (table.Cells.GaveUp)
        {
            return "Couldn't be read: the car gave no good answer, twice in a row. Read it again to try once more.";
        }
        if (waitsForLogFile)
        {
            return "Waiting: while a log file is being written, only the table on screen is read.";
        }
        if (table.Cells.BytesRead == table.Cells.Length)
        {
            return "Reading part of it once more, to be sure it differs.";
        }
        if (table.Cells.BytesRead > 0)
        {
            return $"Being read from the car: {table.Cells.BytesRead} of {table.Cells.Length} bytes so far.";
        }
        return "Not read from the car yet.";
    }

    private static string Differs(LiveTable table, bool writingIsOn)
    {
        bool canStartFromTable = LiveRules.WhyNotStartFromTable(table, table.Names[0].Name, writingIsOn) is null;
        int cells = table.CountDifferingCells();
        string howMany = cells == 1 ? $"1 of {table.CellCount} cells differs" : $"{cells} of {table.CellCount} cells differ";
        string fromTable = canStartFromTable ? ", or from this table to send its values to the car" : "";
        return $"{howMany} between the car and this ROM. {CantBeSent(cells, table.CountDifferingPastLimits(), writingIsOn)}" +
            $"Start from the car to copy its values into this table{fromTable}. " +
            "Switching the car off puts its tables back to what was flashed.";
    }

    // Only while the values could be sent. With a space after it, or "" when there's nothing to say.
    private static string CantBeSent(int differing, int pastLimits, bool writingIsOn)
    {
        if (!writingIsOn || pastLimits == 0)
        {
            return "";
        }
        if (pastLimits == differing)
        {
            return pastLimits == 1
                ? "It can't be sent to the car, as its value is past the table's limits. "
                : "None of them can be sent to the car, as their values are past the table's limits. ";
        }
        return pastLimits == 1
            ? "1 of them can't be sent to the car, as its value is past the table's limits. "
            : $"{pastLimits} of them can't be sent to the car, as their values are past the table's limits. ";
    }
}
