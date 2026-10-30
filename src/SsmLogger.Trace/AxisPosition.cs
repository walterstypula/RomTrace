namespace SsmLogger.Trace;

/// <summary>
/// Where a value falls along a table's axis.
/// </summary>
public static class AxisPosition
{
    /// <summary>
    /// The value's place along the axis, counted in labels: 0 is the first label, 1 the second,
    /// and 1.25 a quarter of the way from the second to the third. A value past either end is
    /// put at that end. The labels can go up or down.
    /// </summary>
    /// <example>With labels 1000, 2000 and 4000, a value of 3000 is at 1.5.</example>
    public static double Find(IReadOnlyList<double> labels, double value)
    {
        int last = labels.Count - 1;
        if (last <= 0)
        {
            return 0;
        }

        bool goesUp = labels[last] >= labels[0];
        if (IsBefore(value, labels[0], goesUp))
        {
            return 0;
        }
        if (IsBefore(labels[last], value, goesUp))
        {
            return last;
        }

        // Find the two labels the value is between, and how far along from the first it is.
        for (int i = 0; i < last; i++)
        {
            double from = labels[i];
            double to = labels[i + 1];
            if (value >= Math.Min(from, to) && value <= Math.Max(from, to))
            {
                if (from == to)
                {
                    return i;
                }
                return i + (value - from) / (to - from);
            }
        }

        // Only an axis whose labels go up and down (a mistake in the ROM) gets here.
        return last;
    }

    // Whether a comes before b along an axis that goes up, or down.
    private static bool IsBefore(double a, double b, bool goesUp)
    {
        if (goesUp)
        {
            return a < b;
        }
        return a > b;
    }
}
