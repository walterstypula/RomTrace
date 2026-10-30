using SsmLogger.Trace;

namespace SsmLogger.RomEditor;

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
            planned = PlanCells(rom, mine, indexes, other.Rom, theirs, interpolate);
        }
        else
        {
            planned = PlanAxis(rom, AxisOf(mine, part), indexes, other.Rom, AxisOf(theirs, part));
        }

        rom.Apply(planned.Edits);
        return new EditResult(planned.Edits.Count, planned.Clamped);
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

        var everyCell = Enumerable.Range(0, mine.SizeX * mine.SizeY).ToList();
        PlannedChange cells = PlanCells(rom, mine, everyCell, other.Rom, theirs, interpolate);
        var edits = new List<ByteEdit>(cells.Edits);
        int clamped = cells.Clamped;

        if (!interpolate)
        {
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
        }

        rom.Apply(edits);
        return new EditResult(edits.Count, clamped);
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

    private static PlannedChange PlanCells(RomImage rom, TableDefinition mine, IReadOnlyList<int> indexes,
        RomImage otherRom, TableDefinition theirs, bool interpolate)
    {
        StoredValues myCells = mine.Cells ?? throw new InvalidOperationException("A switch has no cells to copy.");
        StoredValues theirCells = theirs.Cells ?? throw new InvalidOperationException("The other one is a switch, so it has no cells to copy.");
        List<double> theirValues = otherRom.ReadAllValues(theirCells);

        if (!interpolate)
        {
            if (!ComparedRom.SameShape(mine, theirs))
            {
                throw new InvalidOperationException("The tables are different sizes, so the values can't be copied one for one.");
            }
            return ValueEditor.Plan(rom, myCells, indexes, (index, current) => theirValues[index]);
        }

        // Where each column and row of this table falls in the other one, counted in its cells.
        List<double> columns = PlacesAlong(rom, mine.XAxis, mine.SizeX, otherRom, theirs.XAxis, theirs.SizeX);
        List<double> rows = PlacesAlong(rom, mine.YAxis, mine.SizeY, otherRom, theirs.YAxis, theirs.SizeY);
        return ValueEditor.Plan(rom, myCells, indexes, (index, current) =>
            ValueAt(theirValues, theirs.SizeX, theirs.SizeY, columns[index % mine.SizeX], rows[index / mine.SizeX]));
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
        return ValueEditor.Plan(rom, myValues, indexes, (index, current) => values[index]);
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

    /// <summary>
    /// The value at a place in a table counted in cells (like column 1.5, row 0.25), worked out
    /// from the four cells around it: the nearer a cell, the more it counts.
    /// </summary>
    internal static double ValueAt(IReadOnlyList<double> cells, int width, int height, double column, double row)
    {
        int left = (int)Math.Floor(column);
        int top = (int)Math.Floor(row);
        // On the last column (or row) there's no next one, so the place is just that one.
        int right = Math.Min(left + 1, width - 1);
        int bottom = Math.Min(top + 1, height - 1);
        double across = column - left;
        double down = row - top;

        double alongTop = Between(cells[top * width + left], cells[top * width + right], across);
        double alongBottom = Between(cells[bottom * width + left], cells[bottom * width + right], across);
        return Between(alongTop, alongBottom, down);
    }

    // The value a fraction of the way from a to b.
    private static double Between(double a, double b, double fraction) => a + (b - a) * fraction;
}
