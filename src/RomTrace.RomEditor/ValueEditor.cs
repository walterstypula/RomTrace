using System.Globalization;

namespace RomTrace.RomEditor;

/// <summary>
/// What an edit did.
/// </summary>
/// <param name="Changed">cells whose value changed</param>
/// <param name="Clamped">cells set to the smallest or largest value they can hold, or the definition allows, because the value wanted didn't fit</param>
/// <param name="LeftOut">pasted values that were past the table's edge</param>
/// <param name="Unreachable">cells left as they were, because they're shown at their value times less than 0.1</param>
/// <param name="NotKeptInsideLimits">cells left as they were, because no number the ROM can store there is inside the definition's min and max</param>
/// <param name="PastLimits">cells changed to a value past the definition's min or max, when its limits were being ignored</param>
public sealed record EditResult(int Changed, int Clamped = 0, int LeftOut = 0, int Unreachable = 0, int NotKeptInsideLimits = 0, int PastLimits = 0);

/// <summary>
/// The byte edits a change would make, one per value that changes, how many values didn't fit,
/// how many couldn't be reached at all, how many couldn't be kept inside the limits, and, when
/// the limits weren't kept to, how many values changed end up past them.
/// </summary>
internal sealed record PlannedChange(List<ByteEdit> Edits, int Clamped, int Unreachable = 0, int NotKeptInsideLimits = 0, int PastLimits = 0);

/// <summary>
/// How a value is shown in a table made of several tables put together: value × Factor + Added.
/// </summary>
public sealed record FactorAndAdded(double Factor, double Added)
{
    /// <summary>
    /// A value shown as it is.
    /// </summary>
    public static readonly FactorAndAdded None = new(1, 0);

    public double Show(double value) => value * Factor + Added;
}

/// <summary>
/// The ways the user can change a table's values. Each one is a single step for Undo.
/// </summary>
/// <remarks>
/// A value is turned back into a stored number with the scaling's to_byte formula, then
/// rounded to what the storage type holds. So the value that ends up in the table can differ a
/// little from the one typed: it's the nearest one the ROM can store. A value past the
/// smallest or largest the definition allows is kept at that limit, the same way, unless the
/// edit is given <c>ignoreLimits</c> because the user has said the limits are wrong. A cell that
/// is already past a limit (as the ROM came) can stay there: an edit can leave it as it is or
/// move it back inwards, but never further out.
///
/// Each change can be given <c>shownAs</c>: for each value, how it's shown in a table made of
/// several tables put together, as value × Factor + Added. Then the change is to the values as
/// shown, and the stored ones are set to what gives that: setting 30 where the Factor is 1 and
/// 4 is added stores 26. Without it, values are shown as they are.
///
/// Each change can also be given <c>tableName</c>, the table the values are in, so undoing the
/// change can say which table it was in.
/// </remarks>
public static class ValueEditor
{
    /// <summary>
    /// The smallest Factor a value can be changed through. Below it, the cell is left as it is.
    /// </summary>
    public const double SmallestFactor = 0.1;

    // How far under SmallestFactor a Factor can be and still count as it, for rounding in sums.
    private const double FactorTolerance = 1e-9;

    public static EditResult Set(RomImage rom, StoredValues values, IReadOnlyList<int> indexes, double value, IReadOnlyList<FactorAndAdded>? shownAs = null,
        bool ignoreLimits = false, string? tableName = null) =>
        Change(rom, values, indexes, (index, current) => value, shownAs: shownAs, ignoreLimits: ignoreLimits, tableName: tableName);

    public static EditResult Add(RomImage rom, StoredValues values, IReadOnlyList<int> indexes, double amount, IReadOnlyList<FactorAndAdded>? shownAs = null,
        bool ignoreLimits = false, string? tableName = null) =>
        Change(rom, values, indexes, (index, current) => current + amount, shownAs: shownAs, ignoreLimits: ignoreLimits, tableName: tableName);

    /// <summary>
    /// Multiplies by a factor: 1.1 makes values 10% bigger, 0.9 makes them 10% smaller, and 1
    /// leaves them as they are. Zero and minus factors are taken, as any value can be set; the
    /// result is clamped to what the ROM can store, as for every edit.
    /// </summary>
    public static EditResult MultiplyBy(RomImage rom, StoredValues values, IReadOnlyList<int> indexes, double factor, IReadOnlyList<FactorAndAdded>? shownAs = null,
        bool ignoreLimits = false, string? tableName = null)
    {
        // Not a number, or infinity, would leave every value at nothing, or at the ends of what
        // it can hold.
        if (!double.IsFinite(factor))
        {
            throw new ArgumentException("Multiply by a number, like 1.1 for 10% more.");
        }
        return Change(rom, values, indexes, (index, current) => current * factor, shownAs: shownAs, ignoreLimits: ignoreLimits, tableName: tableName);
    }

    /// <summary>
    /// Moves values up (positive <paramref name="steps"/>) or down by the scaling's fine
    /// increment, or its coarse one.
    /// </summary>
    public static EditResult Step(RomImage rom, StoredValues values, IReadOnlyList<int> indexes, int steps, bool coarse, IReadOnlyList<FactorAndAdded>? shownAs = null,
        bool ignoreLimits = false, string? tableName = null)
    {
        double increment = coarse ? values.Scaling.CoarseIncrement : values.Scaling.FineIncrement;
        return Change(rom, values, indexes, (index, current) => current + steps * increment, nudge: Math.Sign(steps), shownAs: shownAs, ignoreLimits: ignoreLimits, tableName: tableName);
    }

    /// <summary>
    /// Pastes rows of text (like cells copied from Excel) with their top left at
    /// <paramref name="firstIndex"/>. Values past the right or bottom edge are left out; empty
    /// ones leave the cell as it is. If any of them isn't a number, nothing is pasted. A single
    /// column pasted into values that are one row tall goes along the row.
    /// </summary>
    /// <param name="width">how many values are in a row: the table's width, or 1 for a column</param>
    public static EditResult Paste(RomImage rom, StoredValues values, int width, int firstIndex, IReadOnlyList<IReadOnlyList<string>> rows,
        IReadOnlyList<FactorAndAdded>? shownAs = null, bool ignoreLimits = false, string? tableName = null)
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

        EditResult result = Change(rom, values, pasted.Keys.ToList(), (index, current) => pasted[index], shownAs: shownAs, ignoreLimits: ignoreLimits, tableName: tableName);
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
            throw new InvalidOperationException(rom.WhyChecksumsArentEdited("They aren't changed by hand."));
        }

        SwitchState state = table.States.FirstOrDefault(s => s.Name == stateName)
            ?? throw new ArgumentException($"\"{table.Name}\" has no state called \"{stateName}\".");

        byte[] before = rom.ReadBytes(table.SwitchAddress, state.Data.Length);
        if (before.AsSpan().SequenceEqual(state.Data))
        {
            return new EditResult(Changed: 0);
        }

        rom.Apply([new ByteEdit(table.SwitchAddress, before, (byte[])state.Data.Clone())], $"the switch \"{table.Name}\"");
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
    /// <param name="shownAs">how each value is shown, or null (see the class's remarks)</param>
    /// <param name="ignoreLimits">
    /// true to leave out the definition's min and max, for definitions whose limits are wrong.
    /// Values are still kept to what the ROM can store.
    /// </param>
    private static EditResult Change(RomImage rom, StoredValues values, IReadOnlyList<int> indexes, Func<int, double, double> newValue, string? tableName,
        int nudge = 0, IReadOnlyList<FactorAndAdded>? shownAs = null, bool ignoreLimits = false)
    {
        PlannedChange planned = Plan(rom, values, indexes, newValue, nudge, shownAs, applyLimits: !ignoreLimits);
        rom.Apply(planned.Edits, tableName);
        return new EditResult(planned.Edits.Count, planned.Clamped, Unreachable: planned.Unreachable,
            NotKeptInsideLimits: planned.NotKeptInsideLimits, PastLimits: planned.PastLimits);
    }

    /// <summary>
    /// The byte edits that would give each cell the value <paramref name="newValue"/> works out,
    /// without making them yet. A change to several parts of a table at once (its cells and its
    /// axes, say) plans each part, then applies all the edits together, as one step for Undo.
    /// </summary>
    /// <param name="applyLimits">
    /// false to leave out the definition's min and max: for copying values exactly from another
    /// ROM, as a copy must give the same bytes even where they're past the limits, or when the
    /// user has chosen to ignore limits that are wrong. Then the cells changed whose new value
    /// is past a limit are counted, so the user can be told.
    /// </param>
    internal static PlannedChange Plan(RomImage rom, StoredValues values, IReadOnlyList<int> indexes, Func<int, double, double> newValue,
        int nudge = 0, IReadOnlyList<FactorAndAdded>? shownAs = null, bool applyLimits = true)
    {
        if (!values.Scaling.CanConvertBack)
        {
            throw new InvalidOperationException("The definition doesn't say how to turn these values back into stored numbers, so they can't be changed.");
        }

        var edits = new List<ByteEdit>();
        int clamped = 0;
        int unreachable = 0;
        int notKeptInsideLimits = 0;
        int pastLimits = 0;
        foreach (int index in indexes.Distinct())
        {
            CheckIndex(values, index);
            FactorAndAdded shownHere = shownAs is null ? FactorAndAdded.None : shownAs[index];
            // A part whose value isn't a number (a formula dividing by zero, say) gives no total
            // to work back from. Nothing has been written yet, so throwing changes nothing.
            if (!double.IsFinite(shownHere.Factor) || !double.IsFinite(shownHere.Added))
            {
                throw new ArgumentException("A part's value isn't a number there, so nothing was changed.");
            }

            // Times 0, every value is shown the same, so none of them gives what was asked for.
            // Times less than 0, a bigger value is shown smaller, so stepping and clamping would
            // go the wrong way. Times a tiny amount, the value worked back would be huge, and the
            // combined table would hide that. Either way the cell is left as it is.
            // The tolerance is there because sums like 1 - 0.9 come out a hair under 0.1, and
            // exactly a tenth is allowed.
            if (shownHere.Factor < SmallestFactor - FactorTolerance)
            {
                unreachable++;
                continue;
            }

            double current = rom.ReadValue(values, index);
            double storedNow = rom.ReadStored(values, index);

            // The new value is worked out from the value as shown, then turned back into the
            // value that shows as that.
            double wanted = (newValue(index, shownHere.Show(current)) - shownHere.Added) / shownHere.Factor;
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

            bool wasPastLimits = false;
            if (applyLimits)
            {
                double? insideLimits = KeepInsideLimits(values, stored, current, out wasPastLimits);
                if (insideLimits is null)
                {
                    // Nothing the ROM can store here is inside the limits, so the cell is left
                    // as it is rather than be given a value the definition doesn't allow.
                    notKeptInsideLimits++;
                    continue;
                }
                stored = insideLimits.Value;
            }

            if (wasClamped || wasPastLimits)
            {
                clamped++;
            }

            int address = values.AddressOf(index);
            byte[] before = rom.ReadBytes(address, values.Storage.Size);
            byte[] after = values.Storage.ToBytes(stored);
            if (!before.AsSpan().SequenceEqual(after))
            {
                edits.Add(new ByteEdit(address, before, after));
                if (!applyLimits && values.Scaling.IsPastLimits(values.Scaling.ToValue(stored)))
                {
                    pastLimits++;
                }
            }
        }

        return new PlannedChange(edits, clamped, unreachable, notKeptInsideLimits, pastLimits);
    }

    /// <summary>
    /// The stored number, moved if need be so its value is inside the smallest and largest
    /// values allowed. Done after everything else, so stepping past a limit stops at it too.
    /// Null if no stored number near the limit is inside them.
    /// </summary>
    /// <param name="current">the cell's value now, which is always allowed (see <see cref="WidenedToTakeIn"/>)</param>
    /// <param name="moved">true if the value was past a limit and had to be moved</param>
    private static double? KeepInsideLimits(StoredValues values, double stored, double current, out bool moved)
    {
        Scaling limits = WidenedToTakeIn(values.Scaling, current);
        double value = limits.ToValue(stored);
        if (!limits.IsPastLimits(value))
        {
            moved = false;
            return stored;
        }

        moved = true;
        double limit = LimitToKeepTo(limits, value, out string limitName);
        double storedLimit = limits.ToStored(limit);
        if (!double.IsFinite(storedLimit))
        {
            // The limit may be the cell's own value rather than the definition's, after
            // widening, and then it's not the definition's limit to blame.
            if (limit == values.Scaling.Min || limit == values.Scaling.Max)
            {
                throw new ArgumentException($"The definition's {limitName} can't be stored in this table, so nothing was changed.");
            }
            throw new ArgumentException("That value can't be stored in this table.");
        }

        double atLimit = values.Storage.Fit(storedLimit, out _);
        if (!limits.IsPastLimits(limits.ToValue(atLimit)))
        {
            return atLimit;
        }

        // A float has no next stored number one step away.
        if (values.Storage.IsFloat)
        {
            return null;
        }

        // Rounded to a whole stored number, the limit can land just past itself (a max of 10
        // in steps of 0.35 rounds to 10.15). Then the stored number next to it, on the inside,
        // is used.
        foreach (double next in new[] { atLimit - 1, atLimit + 1 })
        {
            double fitted = values.Storage.Fit(next, out bool beyondStorage);
            if (!beyondStorage && !limits.IsPastLimits(limits.ToValue(fitted)))
            {
                return fitted;
            }
        }

        // The limits are closer together than one step, or past what the storage can hold, so
        // no stored number here is inside them. As the cell's own value always counts as
        // inside, in practice this only happens when that value isn't a number, or when the
        // to_byte formula doesn't undo the expression.
        return null;
    }

    /// <summary>
    /// The scaling with its min and max widened, where need be, to take in the cell's value now.
    /// </summary>
    /// <remarks>
    /// A ROM can come with values already past the definition's limits. Limits must never
    /// change a value the user didn't ask to change, so such a cell can stay where it is (like
    /// multiplying by 1), or move back towards the limits, but never further out.
    /// </remarks>
    private static Scaling WidenedToTakeIn(Scaling scaling, double current)
    {
        // A value that isn't a number gives nothing to widen them to.
        if (!double.IsFinite(current))
        {
            return scaling;
        }

        double? min = scaling.Min;
        double? max = scaling.Max;
        if (min is double smallest && current < smallest)
        {
            min = current;
        }
        if (max is double largest && current > largest)
        {
            max = current;
        }
        return scaling with { Min = min, Max = max };
    }

    /// <summary>
    /// The limit a value past the limits is moved to: the max if it's above it, the min if it's
    /// below it.
    /// </summary>
    /// <param name="limitName">"min" or "max", to say which one in a message</param>
    private static double LimitToKeepTo(Scaling limits, double value, out string limitName)
    {
        if (limits.IsAboveMax(value))
        {
            limitName = "max";
            return limits.Max!.Value;
        }
        if (limits.IsBelowMin(value))
        {
            limitName = "min";
            return limits.Min!.Value;
        }

        // A value that isn't a number is neither above nor below, so it goes to whichever
        // limit there is, the max first.
        if (limits.Max is double max)
        {
            limitName = "max";
            return max;
        }
        limitName = "min";
        return limits.Min!.Value;
    }

    private static void CheckIndex(StoredValues values, int index)
    {
        if (index < 0 || index >= values.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), $"There's no cell {index} in the table.");
        }
    }
}
