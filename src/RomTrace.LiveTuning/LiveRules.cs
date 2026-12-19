using RomTrace.PatchRecord;
using RomTrace.RomEditor;

namespace RomTrace.LiveTuning;

/// <summary>
/// What the user, or an agent, may not do while changes go to the car. Each gives the reason in
/// sentences for the user, or null when it's allowed.
/// </summary>
internal static class LiveRules
{
    /// <summary>
    /// Why these edits of the ROM may not be made.
    /// </summary>
    /// <param name="changedBy">who makes them, or null for the user</param>
    public static string? WhyNotChange(IReadOnlyList<LiveTable> tables, IReadOnlyList<ByteEdit> edits, string? changedBy)
    {
        foreach (LiveTable table in tables)
        {
            string name = table.Names[0].Name;
            bool touchesAxes = table.Axes.AreTouchedBy(edits);
            if (changedBy is not null && (touchesAxes || table.IsTouchedBy(edits)))
            {
                return $"Changes to \"{name}\" go to the running engine now, so only the user can make them. Stop sending changes to the car first.";
            }
            if (touchesAxes && table.Axes.Problem == "")
            {
                return $"The axes of \"{name}\" can't be changed while its changes go to the car, as the car goes on using its own. Stop sending changes to the car first.";
            }
        }
        return null;
    }

    /// <summary>
    /// Why these edits may not be made while changes go to the car: the patch in the open ROM has
    /// to stay the one the car has. Undoing or redoing making a patch is refused this way too.
    /// </summary>
    public static string? WhyNotChangePatch(RomPatch? patch, IReadOnlyList<ByteEdit> edits)
    {
        if (patch is null)
        {
            return null;
        }

        bool isTouched = TableAxes.Touches(edits, (int)patch.RomSpace.Start, (int)patch.RomSpace.Length);
        foreach (ChangedPointer pointer in patch.Pointers)
        {
            isTouched = isTouched || TableAxes.Touches(edits, (int)pointer.Address, 4);
        }
        return isTouched
            ? "The patch in this ROM can't be changed while changes go to the car. Stop sending changes to the car first."
            : null;
    }

    /// <summary>
    /// Why this table's values can't be sent to the car.
    /// </summary>
    public static string? WhyNotStartFromTable(LiveTable table, string? name, bool writingIsOn)
    {
        if (!writingIsOn)
        {
            return "Writing to the car is off.";
        }
        if (table.State != LiveTableStates.Differs)
        {
            return $"\"{name}\" isn't known to differ from the car's.";
        }
        if (table.Axes.Problem != "")
        {
            return $"\"{name}\" can't be sent, as {table.Axes.Problem}.";
        }
        if (!table.Axes.AreTheSame)
        {
            return $"The axes of \"{name}\" haven't been compared with the car's yet.";
        }
        if (table.RefusedCells > 0)
        {
            return $"Values of \"{name}\" that the car didn't take are still being put back in this ROM.";
        }
        if (table.CountCellsThatMayBeSent() == 0)
        {
            return $"None of the cells of \"{name}\" that differ can be sent.";
        }
        return null;
    }

    /// <summary>
    /// Why the user has to be asked again before this table's values are sent to the car.
    /// </summary>
    /// <param name="cellsAskedAbout">how many cells the user was told would change in the car</param>
    public static string? WhyAskAgain(LiveTable table, string? name, int? cellsAskedAbout)
    {
        if (cellsAskedAbout is null)
        {
            return "The command doesn't say how many cells the user was asked about.";
        }
        int willChange = table.CountCellsThatMayBeSent();
        if (willChange > cellsAskedAbout)
        {
            return $"{willChange} cells of \"{name}\" would change in the car now, which is more than you were asked about.";
        }
        return null;
    }
}
