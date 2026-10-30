using System.Globalization;
using SsmLogger.Core;

namespace SsmLogger.RomEditor;

/// <summary>
/// How a stored number becomes a value people read, like degrees of timing, and back again.
/// </summary>
/// <param name="Units">e.g. "degrees"</param>
/// <param name="Expression">stored number (x) to value, e.g. "(x*.3515625)-20"</param>
/// <param name="ToByte">value (x) back to the stored number, or null if the definition doesn't say</param>
/// <param name="Format">how to show the value, e.g. "0.00"</param>
/// <param name="FineIncrement">how much one step up or down changes a value</param>
/// <param name="CoarseIncrement">how much one big step changes a value</param>
public sealed record Scaling(string Units, string Expression, string? ToByte, string Format, double FineIncrement, double CoarseIncrement)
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
