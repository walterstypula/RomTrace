using System.Globalization;
using RomTrace.Core;

namespace RomTrace.RomEditor;

/// <summary>
/// How a stored number becomes a value people read, like degrees of timing, and back again.
/// </summary>
/// <param name="Units">e.g. "degrees"</param>
/// <param name="Expression">stored number (x) to value, e.g. "(x*.3515625)-20"</param>
/// <param name="ToByte">value (x) back to the stored number, or null if the definition doesn't say</param>
/// <param name="Format">how to show the value, e.g. "0.00"</param>
/// <param name="FineIncrement">how much one step up or down changes a value</param>
/// <param name="CoarseIncrement">how much one big step changes a value</param>
/// <param name="Min">the smallest value the definition allows, or null if it doesn't say</param>
/// <param name="Max">the largest value the definition allows, or null if it doesn't say</param>
public sealed record Scaling(string Units, string Expression, string? ToByte, string Format, double FineIncrement, double CoarseIncrement,
    double? Min = null, double? Max = null)
{
    /// <summary>
    /// For tables without a scaling: the stored number as it is.
    /// </summary>
    public static readonly Scaling Raw = new("", "x", "x", "0.###", 1, 10);

    public bool CanConvertBack => ToByte is not null;

    public double ToValue(double stored) => ExpressionEvaluator.Evaluate(Expression, stored);

    public double ToStored(double value) =>
        ExpressionEvaluator.Evaluate(ToByte ?? throw new InvalidOperationException("This scaling can't turn values back into stored numbers."), value);

    /// <summary>
    /// True if the value is below <see cref="Min"/> or above <see cref="Max"/>, or isn't a
    /// number at all while there is a limit.
    /// </summary>
    public bool IsPastLimits(double value)
    {
        // Not a number is neither below nor above anything, but it can't be inside the limits
        // either, so it mustn't be let through as if it were.
        if (double.IsNaN(value))
        {
            return Min is not null || Max is not null;
        }
        return IsBelowMin(value) || IsAboveMax(value);
    }

    public bool IsBelowMin(double value) => Min is double min && value < min - LimitTolerance(min);

    public bool IsAboveMax(double value) => Max is double max && value > max + LimitTolerance(max);

    // A value stored as a float, or worked out with a formula, can come out a hair past a limit
    // it was set to exactly (a min of 14.7 is stored as 14.69999981 in a float). That still
    // counts as at the limit.
    private static double LimitTolerance(double limit) => 1e-6 * Math.Max(1, Math.Abs(limit));

    /// <summary>
    /// The value as text, in the definition's format.
    /// </summary>
    public string Show(double value)
    {
        string text = value.ToString(Format, CultureInfo.InvariantCulture);

        // A format of "#" shows 0 as nothing at all, and a tiny negative value rounds to "-0.00".
        // Both should just be zero.
        if (text.Length == 0)
        {
            return "0";
        }
        if (text.StartsWith('-') && text.Skip(1).All(c => c is '0' or '.'))
        {
            return text[1..];
        }
        return text;
    }
}
