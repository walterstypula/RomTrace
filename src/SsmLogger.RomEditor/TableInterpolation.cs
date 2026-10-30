namespace SsmLogger.RomEditor;

/// <summary>
/// Working out a table's value between its cells.
/// </summary>
internal static class TableInterpolation
{
    /// <summary>
    /// The value at a place in a table counted in cells (like column 1.5, row 0.25), worked out
    /// from the four cells around it: the nearer a cell, the more it counts.
    /// </summary>
    public static double ValueAt(IReadOnlyList<double> cells, int width, int height, double column, double row)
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
