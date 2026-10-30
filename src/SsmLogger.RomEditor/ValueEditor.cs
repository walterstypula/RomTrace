using System.Globalization;

namespace SsmLogger.RomEditor;

/// <summary>
/// What an edit did.
/// </summary>
/// <param name="Changed">cells whose value changed</param>
/// <param name="Clamped">cells set to the smallest or largest value they can hold, because the value wanted didn't fit</param>
/// <param name="LeftOut">pasted values that were past the table's edge</param>
public sealed record EditResult(int Changed, int Clamped = 0, int LeftOut = 0);

/// <summary>
/// The byte edits a change would make, one per value that changes, and how many values didn't fit.
/// </summary>
internal sealed record PlannedChange(List<ByteEdit> Edits, int Clamped);

/// <summary>
/// The ways the user can change a table's values. Each one is a single step for Undo.
/// </summary>
/// <remarks>
/// A value is turned back into a stored number with the scaling's to_byte formula, then
/// rounded to what the storage type holds. So the value that ends up in the table can differ a
/// little from the one typed: it's the nearest one the ROM can store.
///
/// Each change can be given <c>added</c>: an amount added to each value before it's shown, for
/// a table made of two tables added together. Then the change is to the values as shown (base
/// + added), and the stored ones are set to what gives that: setting 30 where 4 is added
/// stores 26. Without it, nothing is added.
/// </remarks>
public static class ValueEditor
{
    public static EditResult Set(RomImage rom, StoredValues values, IReadOnlyList<int> indexes, double value, IReadOnlyList<double>? added = null) =>
        Change(rom, values, indexes, (index, current) => value, added: added);

    public static EditResult Add(RomImage rom, StoredValues values, IReadOnlyList<int> indexes, double amount, IReadOnlyList<double>? added = null) =>
        Change(rom, values, indexes, (index, current) => current + amount, added: added);

    /// <summary>
    /// Multiplies by a percentage: 105 makes values 5% bigger, 90 makes them 10% smaller.
    /// </summary>
    public static EditResult MultiplyPercent(RomImage rom, StoredValues values, IReadOnlyList<int> indexes, double percent, IReadOnlyList<double>? added = null) =>
        Change(rom, values, indexes, (index, current) => current * percent / 100, added: added);

    /// <summary>
    /// Moves values up (positive <paramref name="steps"/>) or down by the scaling's fine
    /// increment, or its coarse one.
    /// </summary>
    public static EditResult Step(RomImage rom, StoredValues values, IReadOnlyList<int> indexes, int steps, bool coarse, IReadOnlyList<double>? added = null)
    {
        double increment = coarse ? values.Scaling.CoarseIncrement : values.Scaling.FineIncrement;
        return Change(rom, values, indexes, (index, current) => current + steps * increment, nudge: Math.Sign(steps), added: added);
    }

    /// <summary>
    /// Pastes rows of text (like cells copied from Excel) with their top left at
    /// <paramref name="firstIndex"/>. Values past the right or bottom edge are left out; empty
    /// ones leave the cell as it is. If any of them isn't a number, nothing is pasted. A single
    /// column pasted into values that are one row tall goes along the row.
    /// </summary>
    /// <param name="width">how many values are in a row: the table's width, or 1 for a column</param>
    public static EditResult Paste(RomImage rom, StoredValues values, int width, int firstIndex, IReadOnlyList<IReadOnlyList<string>> rows,
        IReadOnlyList<double>? added = null)
    {
        CheckIndex(values, firstIndex);
        int height = values.Count / width;

        // Values that are one row tall (a 2D table, or the axis across the top) are often a column
        // in a spreadsheet, so a single column pasted into them is laid along the row instead.
        if (height == 1 && IsOneColumn(rows))
        {
            rows = [ColumnAsRow(rows)];
        }

        int left = firstIndex % width;
        int top = firstIndex / width;

        // Read all of it first, so a bad value stops the paste before anything changes.
        var pasted = new Dictionary<int, double>();
        int leftOut = 0;
        for (int row = 0; row < rows.Count; row++)
        {
            for (int column = 0; column < rows[row].Count; column++)
            {
                string text = rows[row][column].Trim();
                if (text.Length == 0)
                {
                    continue;
                }
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                {
                    throw new FormatException($"\"{text}\" isn't a number, so nothing was pasted.");
                }

                int x = left + column;
                int y = top + row;
                if (x >= width || y >= height)
                {
                    leftOut++;
                    continue;
                }
                pasted[y * width + x] = value;
            }
        }

        EditResult result = Change(rom, values, pasted.Keys.ToList(), (index, current) => pasted[index], added: added);
        return result with { LeftOut = leftOut };
    }

    // More than one row, with one value in each.
    private static bool IsOneColumn(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        if (rows.Count < 2)
        {
            return false;
        }
        foreach (IReadOnlyList<string> row in rows)
        {
            if (row.Count != 1)
            {
                return false;
            }
        }
        return true;
    }

    private static List<string> ColumnAsRow(IReadOnlyList<IReadOnlyList<string>> column)
    {
        var row = new List<string>();
        foreach (IReadOnlyList<string> value in column)
        {
            row.Add(value[0]);
        }
        return row;
    }

    /// <summary>
    /// Puts a switch in one of its states.
    /// </summary>
    public static EditResult SetSwitch(RomImage rom, TableDefinition table, string stateName)
    {
        if (table.IsChecksum)
        {
            throw new InvalidOperationException("The checksums are fixed when the ROM is saved. They aren't changed by hand.");
        }

        SwitchState state = table.States.FirstOrDefault(s => s.Name == stateName)
            ?? throw new ArgumentException($"\"{table.Name}\" has no state called \"{stateName}\".");

        byte[] before = rom.ReadBytes(table.SwitchAddress, state.Data.Length);
        if (before.AsSpan().SequenceEqual(state.Data))
        {
            return new EditResult(Changed: 0);
        }

        rom.Apply([new ByteEdit(table.SwitchAddress, before, (byte[])state.Data.Clone())]);
        return new EditResult(Changed: 1);
    }

    /// <summary>
    /// Gives each cell the value <paramref name="newValue"/> works out from its index and current value.
    /// </summary>
    /// <param name="nudge">
    /// For stepping: +1 or -1 to make sure each value moves that way. A small increment can be
    /// less than the difference between two stored numbers, and would otherwise round back to
    /// where it was, so the step would do nothing.
    /// </param>
    /// <param name="added">what's added to each value before it's shown, or null (see the class's remarks)</param>
    private static EditResult Change(RomImage rom, StoredValues values, IReadOnlyList<int> indexes, Func<int, double, double> newValue,
        int nudge = 0, IReadOnlyList<double>? added = null)
    {
        PlannedChange planned = Plan(rom, values, indexes, newValue, nudge, added);
        rom.Apply(planned.Edits);
        return new EditResult(planned.Edits.Count, planned.Clamped);
    }

    /// <summary>
    /// The byte edits that would give each cell the value <paramref name="newValue"/> works out,
    /// without making them yet. A change to several parts of a table at once (its cells and its
    /// axes, say) plans each part, then applies all the edits together, as one step for Undo.
    /// </summary>
    internal static PlannedChange Plan(RomImage rom, StoredValues values, IReadOnlyList<int> indexes, Func<int, double, double> newValue,
        int nudge = 0, IReadOnlyList<double>? added = null)
    {
        if (!values.Scaling.CanConvertBack)
        {
            throw new InvalidOperationException("The definition doesn't say how to turn these values back into stored numbers, so they can't be changed.");
        }

        var edits = new List<ByteEdit>();
        int clamped = 0;
        foreach (int index in indexes.Distinct())
        {
            CheckIndex(values, index);
            double current = rom.ReadValue(values, index);
            double storedNow = rom.ReadStored(values, index);

            // The new value is worked out from the value as shown, and what's added is taken
            // off again before storing it.
            double addedHere = added is null ? 0 : added[index];
            double wanted = newValue(index, current + addedHere) - addedHere;
            double stored = values.Scaling.ToStored(wanted);
            if (!double.IsFinite(stored))
            {
                throw new ArgumentException("That value can't be stored in this table.");
            }
            stored = values.Storage.Fit(stored, out bool wasClamped);

            if (nudge != 0 && stored == storedNow && !values.Storage.IsFloat)
            {
                // Move the stored number by one, whichever way moves the value the way it was
                // asked to go. A bigger stored number usually means a bigger value, but for
                // some scalings (like 100-x) it means a smaller one.
                bool upRaisesValue = values.Scaling.ToValue(storedNow + 1) > current;
                bool wantHigherValue = nudge > 0;
                double next;
                if (wantHigherValue == upRaisesValue)
                {
                    next = storedNow + 1;
                }
                else
                {
                    next = storedNow - 1;
                }
                stored = values.Storage.Fit(next, out wasClamped);
            }

            if (wasClamped)
            {
                clamped++;
            }

            int address = values.AddressOf(index);
            byte[] before = rom.ReadBytes(address, values.Storage.Size);
            byte[] after = values.Storage.ToBytes(stored);
            if (!before.AsSpan().SequenceEqual(after))
            {
                edits.Add(new ByteEdit(address, before, after));
            }
        }

        return new PlannedChange(edits, clamped);
    }

    private static void CheckIndex(StoredValues values, int index)
    {
        if (index < 0 || index >= values.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), $"There's no cell {index} in the table.");
        }
    }
}
