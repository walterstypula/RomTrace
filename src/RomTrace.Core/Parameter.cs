using System.Buffers.Binary;
using System.Globalization;

namespace RomTrace.Core;

/// <summary>
/// One value you can log, like "Engine Speed (rpm)": where it lives in ECU memory
/// and how to turn the raw bytes into a real number.
/// </summary>
/// <remarks>
/// logger.json often offers the same value in several units (Coolant Temperature in F and C).
/// Each of those becomes its own Parameter, so the user just ticks the one they want.
/// </remarks>
public sealed record Parameter(
    string Id,          // from logger.json, e.g. "P8"
    string Name,        // e.g. "Engine Speed"
    string Units,       // e.g. "rpm"
    int Address,        // ECU memory address of the first byte
    int Length,         // number of bytes: 1, 2 or 4
    bool IsFloat,       // true if the 4 bytes hold a float rather than an integer
    int? Bit,           // switches only: which bit of the byte is the on/off value
    string Expression,  // formula from logger.json where x is the raw value, e.g. "x/4"
    string Format)      // .NET number format, e.g. "0.00"
    : ILogParameter
{
    // Whether the bytes hold a whole number that can be below zero.
    public bool IsSigned { get; init; }

    // Whether the least significant byte comes first. ECUs nearly always send the most significant first.
    public bool IsLittleEndian { get; init; }

    // Where a gauge for this value starts and ends, from logger.json. Null when it doesn't say.
    public double? GaugeMin { get; init; }
    public double? GaugeMax { get; init; }

    public string DisplayName => $"{Name} ({Units})";

    /// <summary>
    /// Every ECU address this parameter needs, one per byte.
    /// </summary>
    public IEnumerable<int> Addresses => Enumerable.Range(Address, Length);

    /// <summary>
    /// Turns the raw bytes read from the ECU into the real value, e.g. 0x0FA0 -> 1000 rpm.
    /// </summary>
    public double Convert(ReadOnlySpan<byte> raw)
    {
        if (Bit is int bit)
        {
            return (raw[0] >> bit) & 1;
        }

        if (IsLittleEndian)
        {
            // Turned round, the bytes can be read as big-endian (most significant byte first).
            byte[] turnedRound = raw.ToArray();
            Array.Reverse(turnedRound);
            raw = turnedRound;
        }

        double x = Length switch
        {
            1 when IsSigned => (sbyte)raw[0],
            1 => raw[0],
            2 when IsSigned => BinaryPrimitives.ReadInt16BigEndian(raw),
            2 => BinaryPrimitives.ReadUInt16BigEndian(raw),
            4 when IsFloat => BinaryPrimitives.ReadSingleBigEndian(raw),
            4 when IsSigned => BinaryPrimitives.ReadInt32BigEndian(raw),
            4 => BinaryPrimitives.ReadUInt32BigEndian(raw),
            _ => throw new NotSupportedException($"{DisplayName} is {Length} bytes long, which is not supported."),
        };

        return ExpressionEvaluator.Evaluate(Expression, x);
    }

    public string FormatValue(double value) =>
        double.IsNaN(value) ? "" : value.ToString(Format, CultureInfo.InvariantCulture);

    /// <summary>
    /// Why this parameter's length, formula or format can't be used, or null if they can.
    /// Without this check, a bad one would only show up once reading starts, and stop it.
    /// </summary>
    public string? WhyItCantBeShown()
    {
        try
        {
            // Bytes of 0 are as good as any: this only checks the value can be worked out at all.
            Convert(new byte[Length]);
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException)
        {
            return $"its value can't be worked out: {ex.Message}";
        }

        try
        {
            FormatValue(1234.5);
        }
        catch (FormatException)
        {
            return $"its format \"{Format}\" can't show a number with decimals";
        }

        return null;
    }

    // List boxes call ToString to decide what text to show.
    public override string ToString() => DisplayName;
}
