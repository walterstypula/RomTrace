using RomTrace.RomEditor;

namespace RomTrace.AgentRom;

/// <summary>
/// Finds what a change does to other tables. A definition can give two tables the same axis, or
/// the same cells in other units and with other limits, so a change to one can change tables
/// the agent hasn't looked at.
/// </summary>
public static class SharedValues
{
    /// <summary>
    /// The other cells and axes that a change has changed too.
    /// </summary>
    /// <param name="after">a copy of the ROM as it was, with only this change made to it</param>
    /// <param name="changed">the part the change was made to</param>
    public static List<TablePart> OtherPartsChanged(RomImage after, TablePart changed)
    {
        var others = new List<TablePart>();
        foreach (TableDefinition table in after.Tables)
        {
            foreach (TablePart part in TablePart.Of(table))
            {
                bool isTheOneChanged = ReferenceEquals(part.Values, changed.Values);
                if (!isTheOneChanged && after.IsChanged(part.Values.Address, part.Values.ByteCount))
                {
                    others.Add(part);
                }
            }
        }
        return others;
    }

    /// <summary>
    /// The first switch or checksum table that a change has changed too, though the agent may
    /// change neither. Null if there's none.
    /// </summary>
    /// <param name="after">a copy of the ROM as it was, with only this change made to it</param>
    public static TableDefinition? FindSwitchOrChecksumsChanged(RomImage after)
    {
        foreach (TableDefinition table in after.Tables)
        {
            bool mayNotChange = table.Kind == TableKind.Switch || table.IsChecksum;
            if (mayNotChange && after.IsModified(table))
            {
                return table;
            }
        }

        // One found in the ROM itself isn't among the definition's tables, but saving fixes the
        // checksums in it all the same.
        TableDefinition? found = (after as ThirtyTwoBitRom)?.FoundChecksumTableInUse;
        return found is not null && after.IsModified(found) ? found : null;
    }

    /// <summary>
    /// The first value in these parts that a change turns from a number into something that
    /// isn't one, like 1/x does when x becomes 0. Null if there's none.
    /// </summary>
    /// <param name="before">the ROM without the change</param>
    /// <param name="after">the ROM with the change</param>
    public static ChangedValue? FindNoLongerANumber(RomImage before, RomImage after, List<TablePart> parts)
    {
        foreach (TablePart part in parts)
        {
            for (int i = 0; i < part.Values.Count; i++)
            {
                double old = before.ReadValue(part.Values, i);
                double now = after.ReadValue(part.Values, i);
                if (double.IsFinite(old) && !double.IsFinite(now))
                {
                    return ChangedValue.At(part, i, old, now);
                }
            }
        }
        return null;
    }

    /// <summary>
    /// The first value in these parts that a change takes past its limits, or further past than
    /// it was. Null if there's none.
    /// </summary>
    /// <param name="before">the ROM without the change</param>
    /// <param name="after">the ROM with the change</param>
    public static ChangedValue? FindTakenPastLimits(RomImage before, RomImage after, List<TablePart> parts)
    {
        foreach (TablePart part in parts)
        {
            for (int i = 0; i < part.Values.Count; i++)
            {
                double old = before.ReadValue(part.Values, i);
                double now = after.ReadValue(part.Values, i);
                if (IsTakenPastLimits(part.Values.Scaling, old, now))
                {
                    return ChangedValue.At(part, i, old, now);
                }
            }
        }
        return null;
    }

    // The values are compared, never the stored numbers: with some formulas (like 100-x) a
    // bigger stored number is a smaller value.
    private static bool IsTakenPastLimits(Scaling limits, double old, double now)
    {
        if (limits.IsAboveMax(now))
        {
            bool wasAsFarAbove = limits.IsAboveMax(old) && now <= old;
            return !wasAsFarAbove;
        }
        if (limits.IsBelowMin(now))
        {
            bool wasAsFarBelow = limits.IsBelowMin(old) && now >= old;
            return !wasAsFarBelow;
        }
        // What's left to be past them is a value that isn't a number, like 0/0 gives.
        return limits.IsPastLimits(now) && !double.IsNaN(old);
    }
}
