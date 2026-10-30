using System.Globalization;

namespace SsmLogger.RomEditor;

/// <summary>
/// Colours for a table's values, so its shape shows at a glance: the lowest value is blue, then
/// it goes through cyan, green and yellow, and the highest is red.
/// </summary>
/// <remarks>
/// The definitions don't say how low or high a table's values can go, so the colours run from
/// the lowest value in the table to the highest.
/// </remarks>
public static class ValueColours
{
    // The colours, lowest value first, as red, green and blue from 0 to 255. A value between
    // two of them gets a blend of the two. The numbers are drawn in these colours on a dark page,
    // so they're all bright.
    private static readonly (int Red, int Green, int Blue)[] Colours =
    [
        (96, 165, 250),     // blue
        (34, 211, 238),     // cyan
        (74, 222, 128),     // green
        (250, 204, 21),     // yellow
        (248, 113, 113),    // red
    ];

    /// <summary>
    /// A colour for each value, like "#60a5fa", from the lowest of them (blue) to the highest
    /// (red). A value that isn't a number gets "" (no colour).
    /// </summary>
    public static List<string> ColoursFor(IReadOnlyList<double> values)
    {
        List<double> numbers = values.Where(double.IsFinite).ToList();
        var colours = new List<string>();
        // Min and Max need at least one number, so with none every value just gets no colour.
        if (numbers.Count == 0)
        {
            foreach (double value in values)
            {
                colours.Add("");
            }
            return colours;
        }

        double lowest = numbers.Min();
        double highest = numbers.Max();
        foreach (double value in values)
        {
            colours.Add(double.IsFinite(value) ? ColourFor(value, lowest, highest) : "");
        }
        return colours;
    }

    /// <summary>
    /// The colour for <paramref name="value"/>, where <paramref name="lowest"/> is blue and
    /// <paramref name="highest"/> is red.
    /// </summary>
    public static string ColourFor(double value, double lowest, double highest)
    {
        // Every value the same: there's no low or high, so they all get the first colour.
        if (highest <= lowest)
        {
            return Hex(Colours[0]);
        }

        // How far along the value is, from 0 (lowest) to 1 (highest), then where that falls
        // among the colours: 0 is the first colour, 4 the last, and 1.5 halfway from the
        // second to the third.
        double fraction = Math.Clamp((value - lowest) / (highest - lowest), 0, 1);
        double position = fraction * (Colours.Length - 1);
        int before = (int)Math.Floor(position);
        if (before >= Colours.Length - 1)
        {
            return Hex(Colours[^1]);
        }

        double towardsNext = position - before;
        (int Red, int Green, int Blue) from = Colours[before];
        (int Red, int Green, int Blue) to = Colours[before + 1];
        return Hex((
            Blend(from.Red, to.Red, towardsNext),
            Blend(from.Green, to.Green, towardsNext),
            Blend(from.Blue, to.Blue, towardsNext)));
    }

    // The part of the way from one amount of a colour to another, rounded to a whole number.
    private static int Blend(int from, int to, double towardsTo) =>
        (int)Math.Round(from + (to - from) * towardsTo);

    private static string Hex((int Red, int Green, int Blue) colour) =>
        string.Create(CultureInfo.InvariantCulture, $"#{colour.Red:x2}{colour.Green:x2}{colour.Blue:x2}");
}
