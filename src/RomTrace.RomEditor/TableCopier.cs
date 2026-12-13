using RomTrace.Trace;

namespace RomTrace.RomEditor;

/// <summary>
/// Copies values from a table in another ROM into the same table in the open one. Each copy is
/// a single step for Undo.
/// </summary>
/// <remarks>
/// There are two ways to copy cells:
/// <list type="bullet">
/// <item>Exactly: each value goes to the same column and row, so the tables must be the same shape.</item>
/// <item>Onto the open table's axes (interpolate): each cell gets the value the other table has
/// at this cell's engine speed, load and so on, worked out between the four cells around that
/// place. That's the way to copy when the axes differ, so the values still go with the same
/// conditions. The open table's axes stay as they are.</item>
/// </list>
/// A combined table is copied by its totals: only its base table changes, so that each total
/// is the other ROM's, with the other parts as they are and at the values typed in.
///
/// Copies don't keep to the definition's min and max: the user asked for the other ROM's
/// values, so they're copied exactly, even where they're past those limits.
/// </remarks>
public static class TableCopier
{
    /// <summary>
    /// Copies some values: cells, or values along one of the axes ("x" or "y"). Axis values are
    /// always copied exactly.
    /// </summary>
    public static EditResult CopySelection(RomImage rom, TableDefinition mine, string part, IReadOnlyList<int> indexes,
        ComparedRom other, TableDefinition theirs, bool interpolate)
    {
        PlannedChange planned;
        if (part == "cells")
        {
            planned = PlanCells(rom, mine, indexes, other.Rom, theirs, ReadCells(other.Rom, theirs), interpolate, shownAs: null);
        }
        else
        {
            planned = PlanAxis(rom, AxisOf(mine, part), indexes, other.Rom, AxisOf(theirs, part));
        }

        rom.Apply(planned.Edits, mine.Name);
        return new EditResult(planned.Edits.Count, planned.Clamped, Unreachable: planned.Unreachable);
    }

    /// <summary>
    /// Copies the whole table. Exactly, that's its axes too; interpolated, just its cells. A
    /// switch is put in the state the other one is in.
    /// </summary>
    public static EditResult CopyTable(RomImage rom, TableDefinition mine, ComparedRom other, TableDefinition theirs, bool interpolate)
    {
        if (mine.Kind == TableKind.Switch || theirs.Kind == TableKind.Switch)
        {
            return CopySwitch(rom, mine, other.Rom, theirs);
        }

        PlannedChange cells = PlanCells(rom, mine, EveryCell(mine), other.Rom, theirs, ReadCells(other.Rom, theirs), interpolate, shownAs: null);
        var edits = new List<ByteEdit>(cells.Edits);
        int clamped = cells.Clamped;

        if (!interpolate)
        {
            PlannedChange axes = PlanAxesExactly(rom, mine, other, theirs);
            edits.AddRange(axes.Edits);
            clamped += axes.Clamped;
        }

        rom.Apply(edits, mine.Name);
        return new EditResult(edits.Count, clamped, Unreachable: cells.Unreachable);
    }

    /// <summary>
    /// Copies some of a combined table's totals from the other ROM's combined table of the same
    /// name, by changing only this ROM's base table.
    /// </summary>
    /// <param name="typedValues">the values typed in, by key, that both combined tables are worked out at</param>
    public static EditResult CopyCombinedSelection(RomImage rom, CombinedTable mine, IReadOnlyList<int> indexes,
        ComparedRom other, CombinedTable theirs, IReadOnlyDictionary<string, double> typedValues, bool interpolate)
    {
        List<double> theirTotals = other.TotalsOf(mine, theirs, typedValues);
        PlannedChange planned = PlanCells(rom, mine.Base, indexes, other.Rom, theirs.Base, theirTotals, interpolate, mine.ShownAs(rom, typedValues));
        rom.Apply(planned.Edits, mine.Base.Name);
        return new EditResult(planned.Edits.Count, planned.Clamped, Unreachable: planned.Unreachable);
    }

    /// <summary>
    /// Copies all of a combined table's totals, by changing only this ROM's base table. Exactly,
    /// the base table takes their base table's axes too.
    /// </summary>
    /// <param name="typedValues">the values typed in, by key, that both combined tables are worked out at</param>
    public static EditResult CopyCombinedTable(RomImage rom, CombinedTable mine, ComparedRom other, CombinedTable theirs,
        IReadOnlyDictionary<string, double> typedValues, bool interpolate)
    {
        if (interpolate)
        {
            return CopyCombinedSelection(rom, mine, EveryCell(mine.Base), other, theirs, typedValues, interpolate: true);
        }

        // Checked before the axes, so a different shape is refused for what it is, not for the
        // axes' lengths.
        if (!ComparedRom.SameShape(mine.Base, theirs.Base))
        {
            throw new InvalidOperationException("The tables are different sizes, so the values can't be copied one for one.");
        }
        List<double> theirTotals = other.TotalsOf(mine, theirs, typedValues);
        PlannedChange axes = PlanAxesExactly(rom, mine.Base, other, theirs.Base);

        // The other parts are read at the base's axis values, so new axes change what they add.
        // So the cells are worked out against the new axes, on a copy of the ROM that has them,
        // and nothing changes here until it's all worked out. A copy rather than just the new
        // axis values, as a part's axis can be the same bytes as the base's and must move with it.
        RomImage withNewAxes = rom.CopyAsItIsNow();
        withNewAxes.Apply(axes.Edits, whatChanged: null);
        PlannedChange cells = PlanCells(withNewAxes, mine.Base, EveryCell(mine.Base), other.Rom, theirs.Base, theirTotals,
            interpolate: false, mine.ShownAs(withNewAxes, typedValues));

        // The axes first, as the cells were worked out after them. Undo goes backwards, so it
        // puts the cells back, then the axes.
        var edits = new List<ByteEdit>(axes.Edits);
        edits.AddRange(cells.Edits);
        rom.Apply(edits, mine.Base.Name);
        return new EditResult(edits.Count, axes.Clamped + cells.Clamped, Unreachable: cells.Unreachable);
    }

    private static List<int> EveryCell(TableDefinition table) => Enumerable.Range(0, table.SizeX * table.SizeY).ToList();

    // The other table's cells, row by row.
    private static List<double> ReadCells(RomImage otherRom, TableDefinition theirs)
    {
        StoredValues theirCells = theirs.Cells ?? throw new InvalidOperationException("The other one is a switch, so it has no cells to copy.");
        return otherRom.ReadAllValues(theirCells);
    }

    /// <summary>
    /// The edits that give this table's axes the other table's values, one for one.
    /// </summary>
    private static PlannedChange PlanAxesExactly(RomImage rom, TableDefinition mine, ComparedRom other, TableDefinition theirs)
    {
        var edits = new List<ByteEdit>();
        int clamped = 0;
        foreach (string part in new[] { "x", "y" })
        {
            Axis? myAxis = AxisOf(mine, part);
            Axis? theirAxis = AxisOf(theirs, part);
            // Nothing to copy where the axes already read the same. That includes no axis
            // there at all (like a 2D table's y), and the same fixed labels.
            if (other.SameAxis(rom, myAxis, theirAxis))
            {
                continue;
            }
            if (myAxis?.Values is null || theirAxis?.Values is null)
            {
                throw new InvalidOperationException("One table has fixed labels along an axis where the other has values, so it can't be copied exactly. Copy it onto this table's axes instead.");
            }

            var everyValue = Enumerable.Range(0, myAxis.Values.Count).ToList();
            PlannedChange axis = PlanAxis(rom, myAxis, everyValue, other.Rom, theirAxis);
            edits.AddRange(axis.Edits);
            clamped += axis.Clamped;
        }
        return new PlannedChange(edits, clamped);
    }

    private static EditResult CopySwitch(RomImage rom, TableDefinition mine, RomImage otherRom, TableDefinition theirs)
    {
        if (mine.Kind != theirs.Kind)
        {
            throw new InvalidOperationException("Only one of them is a switch, so it can't be copied.");
        }

        string state = otherRom.SwitchState(theirs)
            ?? throw new InvalidOperationException($"Its bytes in {otherRom.FileName} match none of its states, so there's nothing to copy.");
        return ValueEditor.SetSwitch(rom, mine, state);
    }

    /// <summary>
    /// The edits that copy the other table's values into these cells.
    /// </summary>
    /// <param name="theirValues">the values to copy, row by row on the other table's axes: its cells, or a combined table's totals</param>
    /// <param name="shownAs">how each of this table's cells is shown in a combined table, or null when it's shown as it is</param>
    private static PlannedChange PlanCells(RomImage rom, TableDefinition mine, IReadOnlyList<int> indexes,
        RomImage otherRom, TableDefinition theirs, List<double> theirValues, bool interpolate, IReadOnlyList<FactorAndAdded>? shownAs)
    {
        StoredValues myCells = mine.Cells ?? throw new InvalidOperationException("A switch has no cells to copy.");

        if (!interpolate)
        {
            if (!ComparedRom.SameShape(mine, theirs))
            {
                throw new InvalidOperationException("The tables are different sizes, so the values can't be copied one for one.");
            }
            return ValueEditor.Plan(rom, myCells, indexes, (index, current) => theirValues[index], shownAs: shownAs, applyLimits: false);
        }

        // Where each column and row of this table falls in the other one, counted in its cells.
        List<double> columns = PlacesAlong(rom, mine.XAxis, mine.SizeX, otherRom, theirs.XAxis, theirs.SizeX);
        List<double> rows = PlacesAlong(rom, mine.YAxis, mine.SizeY, otherRom, theirs.YAxis, theirs.SizeY);
        return ValueEditor.Plan(rom, myCells, indexes, (index, current) =>
            TableInterpolation.ValueAt(theirValues, theirs.SizeX, theirs.SizeY, columns[index % mine.SizeX], rows[index / mine.SizeX]),
            shownAs: shownAs, applyLimits: false);
    }

    private static PlannedChange PlanAxis(RomImage rom, Axis? mine, IReadOnlyList<int> indexes, RomImage otherRom, Axis? theirs)
    {
        StoredValues myValues = mine?.Values
            ?? throw new InvalidOperationException("This axis has fixed labels, so it can't be changed.");
        StoredValues theirValues = theirs?.Values
            ?? throw new InvalidOperationException("The other table has no values stored along that axis, so there's nothing to copy.");
        if (myValues.Count != theirValues.Count)
        {
            throw new InvalidOperationException("The axes are different lengths, so they can't be copied one for one.");
        }

        List<double> values = otherRom.ReadAllValues(theirValues);
        return ValueEditor.Plan(rom, myValues, indexes, (index, current) => values[index], applyLimits: false);
    }

    private static Axis? AxisOf(TableDefinition table, string part) => part switch
    {
        "x" => table.XAxis,
        "y" => table.YAxis,
        _ => throw new ArgumentException($"There's no part called \"{part}\"."),
    };

    /// <summary>
    /// Where each of this table's columns (or rows) falls along the other table's, counted in
    /// the other table's cells: 1.5 is halfway between its second and third. It goes by the
    /// axis values. Without stored values on both axes to go by, each one is in the same place,
    /// so then the tables must be as long as each other that way.
    /// </summary>
    private static List<double> PlacesAlong(RomImage rom, Axis? mine, int mySize, RomImage otherRom, Axis? theirs, int theirSize)
    {
        var places = new List<double>();
        if (mine?.Values is not null && theirs?.Values is not null)
        {
            List<double> theirLabels = otherRom.ReadAllValues(theirs.Values);
            foreach (double myLabel in rom.ReadAllValues(mine.Values))
            {
                places.Add(AxisPosition.Find(theirLabels, myLabel));
            }
            return places;
        }

        if (mySize != theirSize)
        {
            throw new InvalidOperationException("The tables are different sizes, and there are no axis values to line them up by, so they can't be copied.");
        }
        for (int i = 0; i < mySize; i++)
        {
            places.Add(i);
        }
        return places;
    }
}
